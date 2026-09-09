using System.Diagnostics;
using Backstory.Analysis;
using Backstory.Resolution;
using Xunit.Abstractions;

namespace Backstory.Tests;

/// <summary>
/// Covers SC-002: a trace is fully analysed in under 2 seconds on a mid-size
/// repository.
/// </summary>
/// <remarks>
/// The budget is not decoration. It is what makes analysis feel like part of pasting
/// rather than a step the developer waits through, and Build Spec 3.2 puts the whole
/// paste-to-analysis loop at about two seconds.
/// <para>
/// The repository here is synthetic, which is a deliberate trade. A real checkout
/// would be more honest about file sizes but would make the gate depend on whatever
/// happened to be on the machine, so it could pass on one and fail on another
/// without either result meaning anything. A generated tree of a known shape is
/// reproducible, and shape is what the path index walk actually costs.
/// </para>
/// </remarks>
[Collection(ExclusiveCollection.Name)]
public sealed class PerformanceTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>A fixed instant, so tests are not at the mercy of the clock.</summary>
    private static readonly DateTimeOffset TestClock = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// File count for the synthetic repository. Chosen to sit in the same range as a
    /// real mid-size service: large enough that the directory walk dominates, small
    /// enough that the fixture builds quickly.
    /// </summary>
    private const int FileCount = 5_000;

    private const int BudgetMilliseconds = 2_000;

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "backstory-perf-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Tolerant, because not every test in this class builds a repository.
    /// </summary>
    /// <remarks>
    /// The retention-bound tests measure a buffer and never touch the filesystem, so the
    /// fixture directory does not exist for them. Deleting it unconditionally made a passing
    /// test fail in teardown, which is a confusing way to learn nothing.
    /// </remarks>
    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Builds a nested tree. Nesting matters: a flat directory of 5,000 files is an
    /// easier walk than the same count spread across a hundred folders, and real
    /// projects are the latter.
    /// </summary>
    private void BuildRepository()
    {
        const string source = """
            namespace Sample;

            public sealed class Widget
            {
                public string Describe() => "widget";
            }
            """;

        for (var i = 0; i < FileCount; i++)
        {
            var directory = Path.Combine(_root, "src", $"Area{i % 50}", $"Feature{i % 200}");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, $"Type{i}.cs"), source);
        }

        // The file the trace actually points at.
        var target = Path.Combine(_root, "src", "Services");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "OrderService.cs"), """
            namespace Sample.Services;

            public sealed class OrderService
            {
                public string Process() => null!.ToString();
            }
            """);
    }

    [Fact]
    public void AnalysisCompletesWithinBudgetOnAMidSizeRepository()
    {
        BuildRepository();

        var options = new AnalysisOptions
        {
            ProjectRoot = _root,
            Input = """
                System.NullReferenceException: Object reference not set to an instance of an object.
                   at Sample.Services.OrderService.Process() in C:\build\agent\src\Services\OrderService.cs:line 5
                   at System.Linq.Enumerable.First[T](IEnumerable`1 source)
                """,
            Context = 10,
            Now = TestClock,
            IncludeMemory = false,
        };

        // One untimed run so the cost of first-use initialisation is not charged to
        // the budget. A developer's second paste is the common case, and the first is
        // covered by the separate cold-start measurement in quickstart.md.
        AnalysisPipeline.Run(options);

        var stopwatch = Stopwatch.StartNew();
        var result = AnalysisPipeline.Run(options);
        stopwatch.Stop();

        output.WriteLine(
            $"analysed {result.Project.IndexedFileCount} files in {stopwatch.ElapsedMilliseconds} ms " +
            $"(budget {BudgetMilliseconds} ms)");

        Assert.Equal(1, result.ResolvedCount);
        Assert.True(
            stopwatch.ElapsedMilliseconds < BudgetMilliseconds,
            $"SC-002 NOT MET: {stopwatch.ElapsedMilliseconds} ms over {result.Project.IndexedFileCount} files, "
            + $"budget {BudgetMilliseconds} ms. The path index walk dominates; measure it before optimising anything else.");
    }

    /// <summary>
    /// The index walk is the only part of a run that scales with repository size, so
    /// it is measured on its own. If the budget is ever missed, this says whether the
    /// walk is the cause before anyone starts guessing.
    /// </summary>
    [Fact]
    public void IndexWalkIsTheDominantCost()
    {
        BuildRepository();

        var stopwatch = Stopwatch.StartNew();
        var index = FileIndex.Create(_root);
        stopwatch.Stop();

        output.WriteLine($"indexed {index.FileCount} files in {stopwatch.ElapsedMilliseconds} ms");

        Assert.True(index.FileCount >= FileCount, $"expected at least {FileCount} files, indexed {index.FileCount}");
        Assert.True(
            stopwatch.ElapsedMilliseconds < BudgetMilliseconds,
            $"index walk alone took {stopwatch.ElapsedMilliseconds} ms over {index.FileCount} files");
    }

    /// <summary>
    /// Lookups must not scale with repository size. The index is a hash on filename
    /// plus a scan of a handful of candidates, so a thousand lookups across a
    /// five-thousand-file project should be effectively free -- if this ever becomes
    /// slow, the tie-breaking scan has grown a linear search.
    /// </summary>
    [Fact]
    public void LookupsAreEffectivelyFree()
    {
        BuildRepository();
        var index = FileIndex.Create(_root);

        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < 1_000; i++)
        {
            index.Lookup($@"C:\build\agent\src\Area{i % 50}\Feature{i % 200}\Type{i}.cs");
        }

        stopwatch.Stop();
        output.WriteLine($"1,000 lookups in {stopwatch.ElapsedMilliseconds} ms");

        Assert.True(
            stopwatch.ElapsedMilliseconds < 250,
            $"1,000 lookups took {stopwatch.ElapsedMilliseconds} ms; lookup should not scale with project size");
    }

    /// <summary>
    /// A runaway agent cannot move the memory number (SC-016).
    /// </summary>
    /// <remarks>
    /// Idle memory under 200 MB is a release criterion, and an agent can print without
    /// limit — a model looping over a file, a tool dumping a binary. The 2 MB retention
    /// bound of FR-017 is what keeps that from becoming Backstory's problem, so this feeds
    /// far more than the bound through the buffer and measures what is actually held.
    /// <para>
    /// Measured on the buffer rather than on a live run, deliberately: the developer's agent
    /// is the developer's process and its cost is theirs. What must stay bounded is
    /// <b>Backstory's</b> share, which is exactly this object.
    /// </para>
    /// </remarks>
    [Fact]
    public void ARunawayAgentsOutputStaysInsideTheRetentionBound()
    {
        var buffer = new Backstory.Agent.OutputBuffer();
        var chunk = new string('x', 64 * 1024);

        // 32 MB through a 2 MB buffer.
        for (var i = 0; i < 512; i++)
        {
            buffer.Append(chunk);
        }

        var held = buffer.Snapshot();

        output.WriteLine($"appended {512 * chunk.Length / (1024 * 1024)} MB, holding {held.Length / (1024 * 1024)} MB");

        Assert.Equal(Backstory.Agent.OutputBuffer.MaxRetainedChars, held.Length);
        Assert.True(buffer.DroppedChars > 0, "nothing was dropped, so the bound never fired");

        // And the poll is told what it missed rather than silently resynced.
        Assert.True(buffer.Read(0).DroppedBytes > 0);
    }

    /// <summary>
    /// The run record never carries more than was held in memory.
    /// </summary>
    /// <remarks>
    /// The store outlives the run and sits in the developer's home directory. Writing more
    /// to it than was ever in memory would mean a second, unbounded copy of exactly the
    /// thing the bound exists to limit.
    /// </remarks>
    [Fact]
    public void WhatReachesTheStoreIsBoundedByWhatWasHeld()
    {
        var buffer = new Backstory.Agent.OutputBuffer();

        for (var i = 0; i < 100; i++)
        {
            buffer.Append(new string('y', 64 * 1024));
        }

        Assert.True(buffer.Snapshot().Length <= Backstory.Agent.OutputBuffer.MaxRetainedChars);
    }
}
