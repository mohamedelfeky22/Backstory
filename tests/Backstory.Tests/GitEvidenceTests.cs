using Backstory.Domain;
using Backstory.Git;

namespace Backstory.Tests;

/// <summary>
/// Git evidence, tested against real repositories built by the fixture.
/// </summary>
/// <remarks>
/// Real Git rather than a fake, because the question is whether Git behaves as the
/// design assumes — how it attributes an uncommitted line, whether staged changes
/// still count as uncommitted, whether a read command touches the index. A fake would
/// answer only what we already believed.
/// </remarks>
public sealed class GitEvidenceTests : IDisposable
{
    private readonly GitRepositoryFixture _repo = new();

    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    public GitEvidenceTests()
    {
        Assert.True(_repo.GitAvailable,
            "git is not on PATH. This feature is about Git, so its absence is a failure rather than a reason to skip.");
    }

    public void Dispose() => _repo.Dispose();

    private static GitEvidenceOptions Options() => new() { Now = Now };

    // --- attribution -------------------------------------------------------

    [Fact]
    public void AttributesACommittedLineToItsCommit()
    {
        var file = _repo.Write("src/Order.cs", "class Order\n{\n    void Go() { }\n}\n");
        _repo.Commit("add order");

        var attribution = BlameReader.Read(_repo.Root, file, 3).Attribution;

        Assert.NotNull(attribution);
        Assert.False(attribution!.IsUncommitted);
        Assert.Equal("Backstory Fixture", attribution.Author);
        Assert.Equal("add order", attribution.Summary);
        Assert.NotEqual(default, attribution.AuthoredAt);
    }

    /// <summary>
    /// Git attributes an uncommitted line to the all-zero commit. Showing a developer
    /// forty zeroes would be technically accurate and useless; the fact that the line
    /// is theirs and unsaved is the point.
    /// </summary>
    [Fact]
    public void ReportsAnUncommittedLineAsUncommittedRatherThanAsZeroes()
    {
        var file = _repo.Write("src/Order.cs", "class Order\n{\n    void Go() { }\n}\n");
        _repo.Commit("add order");
        _repo.Write("src/Order.cs", "class Order\n{\n    void Go() { throw null!; }\n}\n");

        var attribution = BlameReader.Read(_repo.Root, file, 3).Attribution;

        Assert.NotNull(attribution);
        Assert.True(attribution!.IsUncommitted);
        Assert.DoesNotContain("00000000", attribution.Commit, StringComparison.Ordinal);
    }

    // --- history -----------------------------------------------------------

    [Fact]
    public void ListsCommitsInsideTheWindowNewestFirst()
    {
        var file = _repo.Write("src/Order.cs", "1\n");
        _repo.Commit("first");
        _repo.Write("src/Order.cs", "2\n");
        _repo.Commit("second");
        _repo.Write("src/Order.cs", "3\n");
        _repo.Commit("third");

        var (commits, _) = HistoryReader.Read(_repo.Root, file, Now - TimeSpan.FromDays(7));

        Assert.Equal(3, commits.Count);
        Assert.Equal("third", commits[0].Subject);
        Assert.Equal("first", commits[2].Subject);
    }

    [Fact]
    public void ExcludesCommitsOutsideTheWindow()
    {
        var file = _repo.Write("src/Order.cs", "1\n");
        _repo.Commit("first");

        // A window starting in the future excludes everything.
        var (commits, _) = HistoryReader.Read(_repo.Root, file, Now.AddDays(30));

        Assert.Empty(commits);
    }

    // --- working changes ---------------------------------------------------

    [Fact]
    public void ReportsNoChangesForACleanFile()
    {
        var file = _repo.Write("src/Order.cs", "1\n2\n3\n");
        _repo.Commit("clean");

        var change = WorkingChangeReader.Read(_repo.Root, file, 2);

        Assert.False(change.HasChanges);
        Assert.False(change.TouchesFailingLine);
    }

    /// <summary>
    /// The highest-weight signal in the system. A false positive here misranks
    /// everything below it, so the distinction between "this file changed" and "this
    /// LINE changed" has to be exact.
    /// </summary>
    [Fact]
    public void DistinguishesAChangedLineFromAChangedFile()
    {
        var file = _repo.Write("src/Order.cs", string.Join('\n', Enumerable.Range(1, 40).Select(i => $"line {i}")) + "\n");
        _repo.Commit("forty lines");

        // Change line 5 only.
        var edited = Enumerable.Range(1, 40).Select(i => i == 5 ? "line 5 CHANGED" : $"line {i}");
        _repo.Write("src/Order.cs", string.Join('\n', edited) + "\n");

        var atChangedLine = WorkingChangeReader.Read(_repo.Root, file, 5);
        var farAway = WorkingChangeReader.Read(_repo.Root, file, 35);

        Assert.True(atChangedLine.HasChanges);
        Assert.True(atChangedLine.TouchesFailingLine);

        Assert.True(farAway.HasChanges, "the file did change");
        Assert.False(farAway.TouchesFailingLine, "but not at line 35");
    }

    /// <summary>
    /// A line inside the hunk's CONTEXT is not a line the developer changed.
    /// </summary>
    /// <remarks>
    /// A unified diff carries three lines of context either side of every change, so
    /// testing the hunk header's span would report "you changed this line" for any
    /// edit within three lines of it. Section 5.1 pays a Very high weight for the
    /// failing line itself having changed and a High weight for the file merely having
    /// changed; conflating them spends the top band on the wrong evidence and makes
    /// the two signals indistinguishable in practice.
    /// </remarks>
    [Fact]
    public void ContextLinesAreNotChangedLines()
    {
        var file = _repo.Write("src/Order.cs", string.Join('\n', Enumerable.Range(1, 40).Select(i => $"line {i}")) + "\n");
        _repo.Commit("forty lines");

        var edited = Enumerable.Range(1, 40).Select(i => i == 20 ? "line 20 CHANGED" : $"line {i}");
        _repo.Write("src/Order.cs", string.Join('\n', edited) + "\n");

        var changed = WorkingChangeReader.Read(_repo.Root, file, 20);
        Assert.True(changed.TouchesFailingLine, "line 20 is the changed line");

        // Lines 17-19 and 21-23 are context inside the same hunk. They are in the
        // diff; they are not changes.
        foreach (var contextLine in new[] { 17, 18, 19, 21, 22, 23 })
        {
            var context = WorkingChangeReader.Read(_repo.Root, file, contextLine);
            Assert.True(context.HasChanges, $"line {contextLine}: the file did change");
            Assert.False(context.TouchesFailingLine,
                $"line {contextLine} is context inside the hunk, not a line the developer changed");
        }
    }

    /// <summary>
    /// Staged work is still uncommitted. Reporting otherwise would be wrong exactly
    /// when the developer is mid-fix and least able to tolerate a confusing answer.
    /// </summary>
    [Fact]
    public void CountsStagedChangesAsUncommitted()
    {
        var file = _repo.Write("src/Order.cs", "1\n2\n3\n");
        _repo.Commit("clean");

        _repo.Write("src/Order.cs", "1\nCHANGED\n3\n");
        _repo.Stage("src/Order.cs");

        var change = WorkingChangeReader.Read(_repo.Root, file, 2);

        Assert.True(change.HasChanges, "git add does not make work committed");
        Assert.True(change.TouchesFailingLine);
    }

    // --- degradation -------------------------------------------------------

    [Fact]
    public void DegradesWithAReasonWhenNotARepository()
    {
        var plain = Path.Combine(Path.GetTempPath(), "backstory-plain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(plain);

        try
        {
            var (evidence, _) = GitEvidenceReader.Read(
                plain, [(Path.Combine(plain, "a.cs"), 1)], Options());

            var only = Assert.Single(evidence);
            Assert.Equal(GitAvailability.NotARepository, only.Availability);
            Assert.False(string.IsNullOrWhiteSpace(only.Reason), "an absence must be explained");
            Assert.Null(only.Validate());
        }
        finally
        {
            Directory.Delete(plain, recursive: true);
        }
    }

    [Fact]
    public void GathersEvidenceForEveryImplicatedFile()
    {
        var a = _repo.Write("src/A.cs", "1\n2\n3\n");
        var b = _repo.Write("src/B.cs", "1\n2\n3\n");
        _repo.Commit("two files");
        _repo.Write("src/A.cs", "1\nCHANGED\n3\n");

        var (evidence, notices) = GitEvidenceReader.Read(
            _repo.Root, [(a, 2), (b, 2)], Options());

        Assert.Empty(notices);
        Assert.Equal(2, evidence.Count);
        Assert.All(evidence, e => Assert.Null(e.Validate()));

        Assert.True(evidence[0].WorkingChange!.TouchesFailingLine);
        Assert.False(evidence[1].WorkingChange!.HasChanges);
    }

    // --- the constitutional one -------------------------------------------

    /// <summary>
    /// SC-010: the repository is byte-identical after a run.
    /// </summary>
    /// <remarks>
    /// This is the test that <c>GIT_OPTIONAL_LOCKS=0</c> exists for. Without it Git
    /// takes the index lock to refresh it opportunistically during ordinary reads,
    /// and a tool that promised only to read would be writing to the developer's
    /// repository. Nobody would guess that from reading the code, which is why it is
    /// asserted rather than assumed.
    /// </remarks>
    [Fact]
    public void NeverModifiesTheRepository()
    {
        var file = _repo.Write("src/Order.cs", string.Join('\n', Enumerable.Range(1, 20).Select(i => $"line {i}")) + "\n");
        _repo.Commit("initial");
        _repo.Write("src/Order.cs", "line 1\nCHANGED\n" + string.Join('\n', Enumerable.Range(3, 18).Select(i => $"line {i}")) + "\n");

        var before = _repo.SnapshotGitDirectory();

        for (var i = 0; i < 3; i++)
        {
            GitEvidenceReader.Read(_repo.Root, [(file, 2)], Options());
        }

        var after = _repo.SnapshotGitDirectory();

        var changed = before.Keys
            .Where(k => !after.TryGetValue(k, out var hash) || hash != before[k])
            .Concat(after.Keys.Where(k => !before.ContainsKey(k)))
            .ToList();

        Assert.True(changed.Count == 0,
            "reading evidence modified the repository: " + string.Join(", ", changed) +
            ". GIT_OPTIONAL_LOCKS=0 is what prevents this.");
    }

    /// <summary>Determinism: same inputs and same instant, same evidence (SC-013).</summary>
    [Fact]
    public void ProducesIdenticalEvidenceAcrossRuns()
    {
        var file = _repo.Write("src/Order.cs", "1\n2\n3\n");
        _repo.Commit("initial");
        _repo.Write("src/Order.cs", "1\nCHANGED\n3\n");

        var first = GitEvidenceReader.Read(_repo.Root, [(file, 2)], Options()).Evidence;
        var second = GitEvidenceReader.Read(_repo.Root, [(file, 2)], Options()).Evidence;

        Assert.Equal(first[0].WorkingChange!.Diff, second[0].WorkingChange!.Diff);
        Assert.Equal(first[0].Attribution?.Commit, second[0].Attribution?.Commit);
    }
}
