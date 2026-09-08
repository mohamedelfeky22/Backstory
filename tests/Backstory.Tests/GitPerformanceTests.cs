using System.Diagnostics;
using System.Text;
using Backstory.Analysis;
using Backstory.Git;
using Xunit.Abstractions;

namespace Backstory.Tests;

/// <summary>
/// SC-012: analysis including Git evidence completes in under 2 seconds on a
/// mid-size repository.
/// </summary>
/// <remarks>
/// Week 1 measured 694 ms of that budget with no Git at all, and the Git stage is the
/// new variable. It began by spawning four subprocesses per resolved frame — blame,
/// log and two diffs — plus probes, so a trace resolving many frames multiplied a
/// fixed per-spawn cost that on Windows is tens of milliseconds. Whether that fits was
/// a question to measure rather than reason about, and it did not: the stage ran
/// 3,508 ms at the 25-frame window cap against a 2,000 ms budget.
/// <para>
/// The diff and history reads are now one invocation each for the whole stage, and
/// blame — which cannot be batched — runs in concurrent waves. What remains worth
/// measuring is the per-spawn cost itself, because it is the number every other
/// figure here is derived from, and it varies by a factor of two on one machine
/// depending on what else is running.
/// </para>
/// </remarks>
[Collection(ExclusiveCollection.Name)]
public sealed class GitPerformanceTests : IDisposable
{
    private readonly ITestOutputHelper _output;

    private const int FileCount = 5_000;
    private const int BudgetMilliseconds = 2_000;

    /// <summary>How many frames a realistic deep trace resolves into the project.</summary>
    private const int ResolvedFrames = 10;

    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly GitRepositoryFixture _repo = new();

    public GitPerformanceTests(ITestOutputHelper output)
    {
        _output = output;
        Assert.True(_repo.GitAvailable, "git is not on PATH; this feature is about Git.");
    }

    public void Dispose() => _repo.Dispose();

    /// <summary>
    /// Builds a mid-size repository with real history, and returns a trace resolving
    /// <see cref="ResolvedFrames"/> frames into it.
    /// </summary>
    private string BuildRepository()
    {
        const string source = "namespace Sample;\n\npublic sealed class Widget\n{\n    public string Describe() => \"widget\";\n}\n";

        for (var i = 0; i < FileCount; i++)
        {
            _repo.Write($"src/Area{i % 50}/Feature{i % 200}/Type{i}.cs", source);
        }

        // The files the trace points at, each with its own history.
        var trace = new StringBuilder("System.NullReferenceException: Object reference not set.\n");
        for (var i = 0; i < ResolvedFrames; i++)
        {
            _repo.Write($"src/Services/Service{i}.cs",
                "namespace Sample.Services;\n\npublic sealed class Service\n{\n    public string Go() => null!;\n}\n");
        }

        _repo.Commit("initial");

        // A second commit so history has something to list.
        for (var i = 0; i < ResolvedFrames; i++)
        {
            _repo.Write($"src/Services/Service{i}.cs",
                "namespace Sample.Services;\n\npublic sealed class Service\n{\n    public string Go() => null!.ToString();\n}\n");
        }

        _repo.Commit("second pass");

        // And an uncommitted edit, so the diff path is exercised rather than skipped.
        _repo.Write("src/Services/Service0.cs",
            "namespace Sample.Services;\n\npublic sealed class Service\n{\n    public string Go() => null!.ToString(); // edited\n}\n");

        for (var i = 0; i < ResolvedFrames; i++)
        {
            trace.Append(
                $"   at Sample.Services.Service{i}.Go() in /build/src/Services/Service{i}.cs:line 5\n");
        }

        return trace.ToString();
    }

    /// <summary>The gate: the whole analysis, Git included, inside the budget.</summary>
    [Fact]
    public void AnalysisWithGitCompletesWithinBudget()
    {
        var trace = BuildRepository();

        var options = new AnalysisOptions
        {
            ProjectRoot = _repo.Root,
            Input = trace,
            Context = 10,
            Now = Now,
            IncludeGit = true,

            // Memory is stateful and has its own tests; this measures the Git stage.
            IncludeMemory = false,
        };

        // One untimed run, as in the Week 1 benchmark: a developer's second paste is
        // the common case, and cold start is measured separately.
        AnalysisPipeline.Run(options);

        var stopwatch = Stopwatch.StartNew();
        var result = AnalysisPipeline.Run(options);
        stopwatch.Stop();

        _output.WriteLine(
            $"analysed {result.Project.IndexedFileCount} files, {result.ResolvedCount} resolved frames, "
            + $"{result.GitEvidence.Count} with git evidence, in {stopwatch.ElapsedMilliseconds} ms "
            + $"(budget {BudgetMilliseconds} ms)");

        Assert.Equal(ResolvedFrames, result.ResolvedCount);
        Assert.True(
            stopwatch.ElapsedMilliseconds < BudgetMilliseconds,
            $"SC-012 NOT MET: {stopwatch.ElapsedMilliseconds} ms with git enabled over "
            + $"{result.Project.IndexedFileCount} files and {result.ResolvedCount} resolved frames, "
            + $"budget {BudgetMilliseconds} ms. The git stage spawns four subprocesses per resolved "
            + "frame; measure the spawn cost before optimising anything else.");
    }

    /// <summary>
    /// The per-spawn cost on its own, so a missed budget has an explanation rather than
    /// a search.
    /// </summary>
    [Fact]
    public void MeasuresTheCostOfASingleGitInvocation()
    {
        _repo.Write("src/A.cs", "1\n2\n3\n");
        _repo.Commit("one file");

        const int invocations = 20;

        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < invocations; i++)
        {
            GitCommand.Run(_repo.Root, ["rev-parse", "--is-inside-work-tree"]);
        }

        stopwatch.Stop();

        var perSpawn = stopwatch.Elapsed.TotalMilliseconds / invocations;
        _output.WriteLine($"{invocations} git invocations in {stopwatch.ElapsedMilliseconds} ms "
                       + $"({perSpawn:F1} ms per spawn)");

        // One blame per frame, plus three probes, two diffs and one log for the whole
        // stage. This is the number that decides how many frames fit in the budget —
        // before concurrency, which is what buys the margin back.
        _output.WriteLine($"implied serial cost for {ResolvedFrames} frames: "
                       + $"{perSpawn * (ResolvedFrames + 6):F0} ms");

        Assert.True(perSpawn < 200, $"a single git invocation took {perSpawn:F1} ms");
    }

    /// <summary>
    /// The stage at the window cap, which is the worst case the product allows.
    /// </summary>
    /// <remarks>
    /// Ten resolved frames is a comfortable trace. The cap is 25, and the stage cost is
    /// linear in frames, so this is where the budget either holds or does not. Measured
    /// rather than reasoned about, because the answer decides whether an optimisation
    /// is warranted or premature.
    /// </remarks>
    [Fact]
    public void MeasuresTheStageAtTheWindowCap()
    {
        for (var i = 0; i < 25; i++)
        {
            _repo.Write($"src/Deep/File{i}.cs", "namespace S;\n\nclass C\n{\n    void M() { }\n}\n");
        }

        _repo.Commit("deep trace files");

        var targets = Enumerable.Range(0, 25)
            .Select(i => (Path.Combine(_repo.Root, "src", "Deep", $"File{i}.cs"), 5))
            .ToList();

        var stopwatch = Stopwatch.StartNew();
        var (evidence, notices) = GitEvidenceReader.Read(
            _repo.Root, targets, new GitEvidenceOptions { Now = Now, StageBudget = TimeSpan.FromMinutes(1) });
        stopwatch.Stop();

        _output.WriteLine($"git evidence for {evidence.Count} files at the window cap: "
                       + $"{stopwatch.ElapsedMilliseconds} ms (analysis budget {BudgetMilliseconds} ms)");

        Assert.Equal(25, evidence.Count);

        // A gate, not a measurement. This ran at 3,508 ms before the diff and history
        // reads were batched, which failed SC-012 outright: deep traces lost evidence
        // to the stage budget. Batching alone left it host-dependent — passing at a
        // 43 ms spawn and failing at 61 ms — which made the gate flake rather than
        // hold, so blame now runs concurrently too. If it regresses, the cause is
        // almost certainly a query that went back to one serial spawn per file.
        Assert.True(
            stopwatch.ElapsedMilliseconds < BudgetMilliseconds,
            $"SC-012 NOT MET at the window cap: {stopwatch.ElapsedMilliseconds} ms for 25 files, "
            + $"budget {BudgetMilliseconds} ms. Check whether a git query is spawning per file again.");
    }

    /// <summary>
    /// The Git stage alone, separated from the index walk that dominated Week 1.
    /// </summary>
    [Fact]
    public void MeasuresTheGitStageSeparatelyFromTheIndexWalk()
    {
        BuildRepository();

        var targets = Enumerable.Range(0, ResolvedFrames)
            .Select(i => (Path.Combine(_repo.Root, "src", "Services", $"Service{i}.cs"), 5))
            .ToList();

        var stopwatch = Stopwatch.StartNew();
        var (evidence, notices) = GitEvidenceReader.Read(
            _repo.Root, targets, new GitEvidenceOptions { Now = Now });
        stopwatch.Stop();

        _output.WriteLine($"git evidence for {evidence.Count} files in {stopwatch.ElapsedMilliseconds} ms");

        foreach (var notice in notices)
        {
            _output.WriteLine($"  notice: {notice.Detail}");
        }

        // The stage has its own 2-second budget and reports when it fires, so the
        // assertion is that the budget was not needed rather than that it worked.
        Assert.DoesNotContain(notices, n => n.Cap == Domain.CapKind.GitStageBudget);
    }
}
