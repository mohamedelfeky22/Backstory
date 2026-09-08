using Backstory.Domain;
using Backstory.Git;

namespace Backstory.Tests;

/// <summary>
/// Every Git bound that fires must say so.
/// </summary>
/// <remarks>
/// FR-009 requires it and Principle VII is the reason: a developer who cannot tell
/// "nothing changed" from "we stopped looking" has been told nothing, and will act on
/// the difference either way.
/// <para>
/// All three of these bounds fired silently until convergence found them, and each
/// for the same reason — the bound was signalled by a boolean that the caller
/// discarded. Returning notices instead makes ignoring one an act rather than an
/// omission, and these tests are what keep it that way.
/// </para>
/// </remarks>
public sealed class GitBoundsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly GitRepositoryFixture _repo = new();

    public GitBoundsTests() =>
        Assert.True(_repo.GitAvailable, "git is not on PATH; this feature is about Git.");

    public void Dispose() => _repo.Dispose();

    private static GitEvidenceOptions Options(TimeSpan? budget = null) => new()
    {
        Now = Now,
        StageBudget = budget ?? GitEvidenceOptions.DefaultStageBudget,
    };

    [Fact]
    public void ReportsNothingWhenNoBoundFires()
    {
        var file = _repo.Write("src/A.cs", "1\n2\n3\n");
        _repo.Commit("small");

        var (_, notices) = GitEvidenceReader.Read(_repo.Root, [(file, 2)], Options());

        Assert.Empty(notices);
    }

    /// <summary>
    /// A zero budget skips every file. The evidence is absent, and the developer is
    /// told why rather than being shown an empty section.
    /// </summary>
    [Fact]
    public void ReportsTheStageBudgetWhenItRunsOut()
    {
        var a = _repo.Write("src/A.cs", "1\n2\n3\n");
        var b = _repo.Write("src/B.cs", "1\n2\n3\n");
        _repo.Commit("two files");

        var (evidence, notices) = GitEvidenceReader.Read(
            _repo.Root, [(a, 2), (b, 2)], Options(budget: TimeSpan.Zero));

        var notice = Assert.Single(notices);
        Assert.Equal(CapKind.GitStageBudget, notice.Cap);
        Assert.Contains("ran out of time", notice.Detail, StringComparison.Ordinal);

        // And each skipped file carries its own reason, so nothing looks like an
        // absence of change.
        Assert.All(evidence, e =>
        {
            Assert.Equal(GitAvailability.TimedOut, e.Availability);
            Assert.False(string.IsNullOrWhiteSpace(e.Reason));
            Assert.Null(e.Validate());
        });
    }

    /// <summary>
    /// A file under active development can have far more commits in a week than the
    /// list shows. Capping is right; not saying so is not.
    /// </summary>
    [Fact]
    public void ReportsTheCommitCapWhenHistoryIsLonger()
    {
        _repo.Write("src/A.cs", "0\n");
        _repo.Commit("initial");

        for (var i = 1; i <= HistoryReader.MaxCommits + 3; i++)
        {
            _repo.Write("src/A.cs", $"{i}\n");
            _repo.Commit($"change {i}");
        }

        var file = Path.Combine(_repo.Root, "src", "A.cs");
        var (evidence, notices) = GitEvidenceReader.Read(_repo.Root, [(file, 1)], Options());

        Assert.Equal(HistoryReader.MaxCommits, evidence[0].RecentCommits.Count);

        var notice = Assert.Single(notices, n => n.Cap == CapKind.CommitHistory);
        Assert.Contains("older commits", notice.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A generated file's uncommitted diff can be megabytes. Truncating it protects
    /// the analysis; saying nothing about it misleads the reader about what changed.
    /// </summary>
    [Fact]
    public void ReportsTheDiffCapWhenTheDiffIsEnormous()
    {
        var lines = Enumerable.Range(1, 4_000).Select(i => $"line {i}");
        _repo.Write("src/Generated.cs", string.Join('\n', lines) + "\n");
        _repo.Commit("generated");

        // Rewrite every line, so the diff is roughly twice the file.
        var rewritten = Enumerable.Range(1, 4_000).Select(i => $"line {i} CHANGED with padding {new string('x', 40)}");
        _repo.Write("src/Generated.cs", string.Join('\n', rewritten) + "\n");

        var file = Path.Combine(_repo.Root, "src", "Generated.cs");
        var (evidence, notices) = GitEvidenceReader.Read(_repo.Root, [(file, 1)], Options());

        Assert.True(evidence[0].WorkingChange!.DiffTruncated, "the diff should have exceeded the cap");

        var notice = Assert.Single(notices, n => n.Cap == CapKind.DiffSize);
        Assert.Contains("truncated", notice.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Aggregated per bound rather than per file: twenty notices saying the same thing
    /// would bury the analysis they are attached to, which is the failure the caps
    /// exist to prevent in the first place.
    /// </summary>
    [Fact]
    public void AggregatesOneNoticePerBoundRatherThanOnePerFile()
    {
        var files = new List<(string, int)>();
        for (var i = 0; i < 5; i++)
        {
            files.Add((_repo.Write($"src/F{i}.cs", "1\n2\n3\n"), 2));
        }

        _repo.Commit("five files");

        var (_, notices) = GitEvidenceReader.Read(_repo.Root, files, Options(budget: TimeSpan.Zero));

        var budgetNotices = notices.Count(n => n.Cap == CapKind.GitStageBudget);
        Assert.Equal(1, budgetNotices);
        Assert.Contains("5 file(s)", notices[0].Detail, StringComparison.Ordinal);
    }
}
