using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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
    /// The same guarantee where it is actually at risk: FR-035 and SC-013 with the
    /// Git stage running.
    /// </summary>
    /// <remarks>
    /// The test above runs with both stateful stages switched off, which is the least
    /// interesting path — a pure function over a file index was never the thing likely
    /// to vary. Git is. It reports commit dates, it decides what counts as recent, it
    /// spawns processes whose output arrives in whatever order the operating system
    /// feels like, and blame now runs several files at a time. Every one of those is a
    /// way for two runs over one repository to disagree.
    /// <para>
    /// The clock is the reason this is testable at all. Recency signals are relative to
    /// an instant, and a stage that read the clock itself would produce a different
    /// document every time the minute rolled over — so the instant is an input, fixed
    /// here, and identical output becomes a claim that can be checked rather than
    /// hoped for.
    /// </para>
    /// </remarks>
    [Fact]
    public void ProducesIdenticalOutputWithGitEnabled()
    {
        using var repo = new GitRepositoryFixture();
        Assert.True(repo.GitAvailable, "git is not on PATH; this test is about the git stage.");

        const string before = "namespace Sample;\n\npublic sealed class Service\n{\n    public string Go() => null!;\n}\n";
        const string after = "namespace Sample;\n\npublic sealed class Service\n{\n    public string Go() => null!.ToString();\n}\n";
        const string edited = "namespace Sample;\n\npublic sealed class Service\n{\n    public string Go() => null!.ToString(); // edited\n}\n";

        const int fileCount = 12;

        // Several files, so the concurrent blame waves have something to reorder, and
        // two commits, so history has something to sort.
        for (var i = 0; i < fileCount; i++)
        {
            repo.Write($"src/Service{i}.cs", before);
        }

        repo.Commit("initial");

        for (var i = 0; i < fileCount; i++)
        {
            repo.Write($"src/Service{i}.cs", after);
        }

        repo.Commit("second pass");

        // And an uncommitted edit, so the working-diff path is exercised rather than
        // skipped — it is the highest-weight signal and the one most able to vary.
        repo.Write("src/Service0.cs", edited);

        var trace = new StringBuilder("System.NullReferenceException: boom\n");
        for (var i = 0; i < fileCount; i++)
        {
            trace.Append(CultureInfo.InvariantCulture, $"   at Sample.Service.Go() in /build/src/Service{i}.cs:line 5\n");
        }

        var options = new AnalysisOptions
        {
            ProjectRoot = repo.Root,
            Input = trace.ToString(),
            Context = 3,
            Now = TestClock,
            IncludeGit = true,
            IncludeMemory = false,
        };

        var renders = new List<string>();

        for (var i = 0; i < 5; i++)
        {
            var result = AnalysisPipeline.Run(options);
            renders.Add(JsonSerializer.Serialize(result, AnalysisJsonContext.Default.AnalysisResult));
        }

        // Not vacuous: the runs being compared have to have gathered evidence and
        // ranked something, or five identical empty documents would pass.
        var first = JsonDocument.Parse(renders[0]).RootElement;
        Assert.Equal(fileCount, first.GetProperty("git_evidence").GetArrayLength());
        Assert.True(first.GetProperty("suspects").GetArrayLength() > 0);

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
