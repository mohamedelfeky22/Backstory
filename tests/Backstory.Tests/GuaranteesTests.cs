using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Backstory.Analysis;
using Backstory.Brief;
using Backstory.Briefs;
using Backstory.Cli;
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

    /// <summary>
    /// FR-036, stated as a boundary rather than as a habit: the two places Backstory
    /// may write, and nowhere else.
    /// </summary>
    /// <remarks>
    /// Week 1 could not write anything at all, and the guarantee needed no test
    /// because the API was banned outright. Week 2 gave two projects a write surface,
    /// so it now needs one. This runs the whole pipeline with both stateful stages on
    /// — Git spawning subprocesses inside the work tree, the case store recording —
    /// and then composes and files a brief, which is the only thing that writes into
    /// the project at all.
    /// <para>
    /// The snapshot covers <c>.git</c> too. A read command that took the index lock to
    /// refresh it opportunistically would be a write to the repository, and it is the
    /// one way an ordinary Git read stops being a read.
    /// </para>
    /// </remarks>
    [Fact]
    public void WritesNothingOutsideTheBriefDirectoryAndTheStore()
    {
        using var repo = new GitRepositoryFixture();
        Assert.True(repo.GitAvailable, "git is not on PATH; this test is about the git stage.");

        repo.Write("src/OrderService.cs",
            "namespace MyApp.Services;\npublic sealed class OrderService\n{\n    public string Process() => null!;\n}\n");

        repo.Commit("initial");

        repo.Write("src/OrderService.cs",
            "namespace MyApp.Services;\npublic sealed class OrderService\n{\n    public string Process() => null!.ToString();\n}\n");

        var storePath = Path.Combine(_root, "store", "cases.db");

        var options = new AnalysisOptions
        {
            ProjectRoot = repo.Root,
            Input = "System.NullReferenceException: boom\n"
                  + "   at MyApp.Services.OrderService.Process(Order o) in /build/src/OrderService.cs:line 4\n",
            Context = 3,
            Now = TestClock,
            IncludeGit = true,
            IncludeMemory = true,
            StorePath = storePath,
        };

        var before = Snapshot(repo.Root);
        var result = AnalysisPipeline.Run(options);

        // The analysis alone writes nothing into the project — not a file, not a lock,
        // not a refreshed index.
        Assert.Equal(before, Snapshot(repo.Root));

        // And it is not vacuous: the run really did use both stages.
        Assert.NotEmpty(result.GitEvidence);
        Assert.NotNull(result.CaseId);
        Assert.True(File.Exists(storePath), "the case store was never written, so this proves nothing.");

        var brief = BriefComposer.Compose(new BriefInput { Result = result, Now = TestClock });
        var briefPath = BriefWriter.Write(repo.Root, "case-under-test", brief.Markdown);

        var after = Snapshot(repo.Root);
        var added = after.Keys.Except(before.Keys).ToList();

        Assert.NotEmpty(added);
        Assert.All(added, path => Assert.StartsWith(
            Path.Combine(repo.Root, ".backstory"), path, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(briefPath, added);

        // Nothing that already existed was touched, only new files under .backstory/.
        foreach (var (path, hash) in before)
        {
            Assert.Equal(hash, after[path]);
        }
    }

    /// <summary>
    /// SC-014 re-verified with the Git stage running, which is the first thing in the
    /// product that could reach a network at all.
    /// </summary>
    /// <remarks>
    /// The ban lists and the subcommand allowlist stop Backstory <i>calling</i>
    /// anything networked, and both are tested elsewhere. What they cannot rule out is
    /// Git reaching a remote on its own account during a command that looks local. So
    /// the repository here is given a remote at an address nothing answers on: if any
    /// part of the stage consulted it, this would stall on a connect timeout instead
    /// of finishing, and the analysis would differ from the same repository without
    /// one.
    /// </remarks>
    [Fact]
    public void TheGitStageMakesNoNetworkRequest()
    {
        using var repo = new GitRepositoryFixture();
        Assert.True(repo.GitAvailable, "git is not on PATH; this test is about the git stage.");

        repo.Write("src/OrderService.cs",
            "namespace MyApp.Services;\npublic sealed class OrderService\n{\n    public string Process() => null!;\n}\n");

        repo.Commit("initial");
        repo.Write("src/OrderService.cs",
            "namespace MyApp.Services;\npublic sealed class OrderService\n{\n    public string Process() => null!.ToString();\n}\n");

        var options = new AnalysisOptions
        {
            ProjectRoot = repo.Root,
            Input = "System.NullReferenceException: boom\n"
                  + "   at MyApp.Services.OrderService.Process(Order o) in /build/src/OrderService.cs:line 4\n",
            Context = 3,
            Now = TestClock,
            IncludeGit = true,
            IncludeMemory = false,
        };

        var withoutRemote = JsonSerializer.Serialize(
            AnalysisPipeline.Run(options), AnalysisJsonContext.Default.AnalysisResult);

        // 198.51.100.0/24 is reserved for documentation and is not routable, and port
        // 9 discards. Nothing can answer here.
        Assert.True(
            repo.Git("remote", "add", "origin", "http://198.51.100.1:9/backstory-must-never-fetch.git").Ok,
            "the remote was not configured, so this test proves nothing.");

        Assert.True(repo.Git("config", "branch.main.remote", "origin").Ok);
        Assert.True(repo.Git("config", "branch.main.merge", "refs/heads/main").Ok);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var withRemote = JsonSerializer.Serialize(
            AnalysisPipeline.Run(options), AnalysisJsonContext.Default.AnalysisResult);
        stopwatch.Stop();

        Assert.Equal(withoutRemote, withRemote);

        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"the analysis took {stopwatch.ElapsedMilliseconds} ms against an unreachable remote, "
            + "which is what waiting on a connect timeout looks like.");
    }

    private Dictionary<string, string> Snapshot() => Snapshot(_root);

    private static Dictionary<string, string> Snapshot(string root)
    {
        var sums = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                sums[file] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            }
            catch (IOException)
            {
                // A file Git holds open is not one this snapshot can read, and not one
                // the tool under test would have written either.
            }
        }

        return sums;
    }
}
