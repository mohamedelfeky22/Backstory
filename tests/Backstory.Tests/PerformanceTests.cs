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

    public void Dispose() => Directory.Delete(_root, recursive: true);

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
}
