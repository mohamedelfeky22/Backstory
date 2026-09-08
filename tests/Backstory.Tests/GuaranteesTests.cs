using System.Security.Cryptography;
using System.Text.Json;
using Backstory.Analysis;
using Backstory.Domain;

namespace Backstory.Tests;

/// <summary>
/// These verify constitutional guarantees rather than features. They are the reason
/// a developer can hand Backstory a crash on a machine holding their real work.
/// </summary>
public sealed class GuaranteesTests : IDisposable
{
    private const string SampleTrace = """
        System.NullReferenceException: Object reference not set to an instance of an object.
           at MyApp.Services.OrderService.Process(Order order) in C:\build\agent\src\Services\OrderService.cs:line 4
           at System.Linq.Enumerable.First[T](IEnumerable`1 source)
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "backstory-tests-" + Guid.NewGuid().ToString("N"));

    public GuaranteesTests()
    {
        var services = Path.Combine(_root, "src", "Services");
        Directory.CreateDirectory(services);

        File.WriteAllText(Path.Combine(services, "OrderService.cs"), """
            namespace MyApp.Services;
            public sealed class OrderService
            {
                public string Process() => null!.ToString();
            }
            """);

        File.WriteAllText(Path.Combine(_root, "README.md"), "# fixture\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>A fixed instant, so tests are not at the mercy of the clock.</summary>
    private static readonly DateTimeOffset TestClock = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private AnalysisOptions Options() => new()
    {
        ProjectRoot = _root,
        Input = SampleTrace,
        Context = 3,
        Now = TestClock,

        // These tests assert determinism and read-only behaviour over the analysis
        // itself; Git has its own suite, and leaving it out keeps the temp fixture
        // from needing to be a repository.
        IncludeGit = false,

        // Case memory is deliberately stateful: Section 9's whole value is that the
        // second occurrence of an error differs from the first. Demanding
        // byte-identical output across two runs that mutate a shared store would make
        // case memory impossible rather than making the product more deterministic.
        // FR-035 promises identical output for identical INPUTS, and the store is one
        // of them. Its behaviour is specified by CaseStoreTests instead.
        //
        // Disabling it here also keeps the suite out of the developer's real store,
        // which these tests were quietly writing to until this was noticed.
        IncludeMemory = false,
    };

    /// <summary>
    /// Covers SC-007 and FR-026. Dictionary enumeration order is not guaranteed, so a
    /// collection rendered without an explicit sort produces different bytes on
    /// different runs. Determinism is what lets a developer trust that a second look
    /// at the same crash says the same thing.
    /// </summary>
    [Fact]
    public void ProducesIdenticalOutputAcrossRuns()
    {
        var renders = new List<string>();

        for (var i = 0; i < 5; i++)
        {
            var result = AnalysisPipeline.Run(Options());
            renders.Add(JsonSerializer.Serialize(result, AnalysisJsonContext.Default.AnalysisResult));
        }

        Assert.All(renders, render => Assert.Equal(renders[0], render));
    }

    /// <summary>
    /// Covers SC-006 and Principle VI. Two tools writing to the same working tree,
    /// one without an approval flow, is a class of bug nobody should have to debug
    /// during an outage.
    /// </summary>
    [Fact]
    public void NeverWritesToTheProject()
    {
        var before = Snapshot();
        AnalysisPipeline.Run(Options());
        var after = Snapshot();

        Assert.Equal(before, after);
    }

    /// <summary>
    /// Covers research R3. The trace records C:\build\agent\src\..., which exists on
    /// no developer's machine. Matching on the longest shared trailing segments is
    /// what makes a trace from CI, or from a colleague, usable at all.
    /// </summary>
    [Fact]
    public void ResolvesAcrossBuildPaths()
    {
        var result = AnalysisPipeline.Run(Options());

        Assert.Equal(1, result.ResolvedCount);
        var window = Assert.Single(result.Windows);
        Assert.Equal(4, window.FocusLine);

        // The framework frame is reported, not dropped.
        Assert.Equal(2, result.Frames.Count);
        Assert.NotNull(result.Frames[1].UnresolvedReason);
    }

    /// <summary>
    /// The invariant behind Principle VII: a frame is either resolved or carries a
    /// reason. It can never quietly disappear.
    /// </summary>
    [Fact]
    public void AccountsForEveryFrame()
    {
        var result = AnalysisPipeline.Run(Options());

        Assert.Null(result.Validate());

        var accounted = result.ResolvedCount;
        foreach (var frame in result.Frames)
        {
            if (frame.UnresolvedReason is not null)
            {
                accounted++;
            }
        }

        Assert.Equal(result.Frames.Count, accounted);
    }

    /// <summary>Detection is best-effort but should manage its own reference language.</summary>
    [Fact]
    public void DetectsProjectMetadata()
    {
        var result = AnalysisPipeline.Run(Options());

        Assert.True(result.Project.IndexedFileCount > 0, "index is empty");
        Assert.False(result.Project.IsGitWorkingTree);
    }

    private Dictionary<string, string> Snapshot()
    {
        var sums = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            sums[file] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return sums;
    }
}
