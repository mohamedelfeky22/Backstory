using Backstory.Domain;
using Backstory.Ranking;

namespace Backstory.Tests;

/// <summary>
/// Suspect ranking. Pure arithmetic over named signals, so every case here is built
/// from data with no repository, clock or filesystem in sight.
/// </summary>
public sealed class RankingTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private static RankingContext Context(
        DateTimeOffset? dependencyChangedAt = null,
        PriorOccurrence? prior = null) => new()
        {
            Now = Now,
            DependencyLastChangedAt = dependencyChangedAt,
            PriorOccurrence = prior,
        };

    private static Frame ResolvedFrame(int ordinal, string path, int line = 10) => new Frame
    {
        Ordinal = ordinal,
        Raw = $"at App.Thing{ordinal}()",
        Symbol = $"App.Thing{ordinal}",
        RawSymbol = $"App.Thing{ordinal}",
        FileRef = path,
        Line = line,
    }.AsResolved(path);

    private static GitEvidence Evidence(
        string path,
        bool hasChanges = false,
        bool touchesLine = false,
        DateTimeOffset? lastCommitAt = null) => new()
        {
            Path = path,
            Availability = GitAvailability.Available,
            WorkingChange = new WorkingChange
            {
                HasChanges = hasChanges,
                TouchesFailingLine = touchesLine,
                Diff = hasChanges ? "@@ -1,1 +1,1 @@\n-old\n+new\n" : string.Empty,
                DiffTruncated = false,
            },
            RecentCommits = lastCommitAt is { } at
                ?
                [
                    new CommitSummary
                    {
                        Commit = "abc1234",
                        Author = "Dev",
                        AuthoredAt = at,
                        Subject = "recent work",
                    },
                ]
                : [],
        };

    // --- the invariant that carries Principle VII --------------------------

    /// <summary>
    /// A score exceeding its stated reasons is a confidence value in disguise, which
    /// FR-013 forbids and which the whole ranking design exists to avoid.
    /// </summary>
    [Fact]
    public void ScoreAlwaysEqualsTheSumOfItsSignals()
    {
        var frames = new[]
        {
            ResolvedFrame(0, "/p/A.cs"),
            ResolvedFrame(1, "/p/B.cs"),
            ResolvedFrame(2, "/p/C.cs"),
        };

        var evidence = new[]
        {
            Evidence("/p/A.cs", hasChanges: true, touchesLine: true, lastCommitAt: Now.AddHours(-2)),
            Evidence("/p/B.cs", hasChanges: true, lastCommitAt: Now.AddDays(-5)),
            Evidence("/p/C.cs"),
        };

        var suspects = SuspectRanker.Rank(frames, evidence, Context(
            dependencyChangedAt: Now.AddHours(-1),
            prior: Solved(Now.AddDays(-9))));

        Assert.NotEmpty(suspects);
        foreach (var suspect in suspects)
        {
            Assert.Null(suspect.Validate());
            Assert.Equal(suspect.Signals.Sum(s => s.Weight), suspect.Score);
        }
    }

    // --- ordering ----------------------------------------------------------

    /// <summary>
    /// Section 5.1's bands, in order: a line-level match outranks a file-level one,
    /// which outranks mere membership of the project.
    /// </summary>
    [Fact]
    public void LineLevelEvidenceOutranksFileLevelWhichOutranksMembership()
    {
        var frames = new[]
        {
            ResolvedFrame(0, "/p/Membership.cs"),
            ResolvedFrame(1, "/p/FileChanged.cs"),
            ResolvedFrame(2, "/p/LineChanged.cs"),
        };

        var evidence = new[]
        {
            Evidence("/p/Membership.cs"),
            Evidence("/p/FileChanged.cs", hasChanges: true),
            Evidence("/p/LineChanged.cs", hasChanges: true, touchesLine: true),
        };

        var suspects = SuspectRanker.Rank(frames, evidence, Context());

        Assert.Equal("/p/LineChanged.cs", suspects[0].Path);
        Assert.Equal("/p/FileChanged.cs", suspects[1].Path);
        Assert.Equal("/p/Membership.cs", suspects[2].Path);

        Assert.Equal(1, suspects[0].Rank);
        Assert.Equal(3, suspects[2].Rank);
    }

    /// <summary>
    /// With nothing to separate two suspects, the one nearer the throw site wins.
    /// Deterministic, so repeated runs agree (FR-035).
    /// </summary>
    [Fact]
    public void TiesBreakByFrameOrdinalAndAreStable()
    {
        var frames = new[]
        {
            ResolvedFrame(5, "/p/Later.cs"),
            ResolvedFrame(1, "/p/Nearer.cs"),
            ResolvedFrame(3, "/p/Middle.cs"),
        };

        var evidence = new[]
        {
            Evidence("/p/Later.cs"),
            Evidence("/p/Nearer.cs"),
            Evidence("/p/Middle.cs"),
        };

        for (var run = 0; run < 5; run++)
        {
            var suspects = SuspectRanker.Rank(frames, evidence, Context());

            Assert.Equal(1, suspects[0].FrameOrdinal);
            Assert.Equal(3, suspects[1].FrameOrdinal);
            Assert.Equal(5, suspects[2].FrameOrdinal);
        }
    }

    // --- completeness ------------------------------------------------------

    /// <summary>
    /// FR-014. A developer who disagrees with the ranking needs to see what was ranked
    /// below it, so a suspect with no evidence is still listed.
    /// </summary>
    [Fact]
    public void ListsEveryResolvedFrameEvenWithNoGitEvidenceAtAll()
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs"), ResolvedFrame(1, "/p/B.cs") };

        var suspects = SuspectRanker.Rank(frames, [], Context());

        Assert.Equal(2, suspects.Count);
        Assert.All(suspects, s => Assert.Equal(SignalWeights.High, s.Score));
        Assert.All(suspects, s => Assert.Single(s.Signals));
    }

    [Fact]
    public void UnresolvedFramesAreNotSuspects()
    {
        var unresolved = new Frame
        {
            Ordinal = 0,
            Raw = "at System.Thing()",
            Symbol = "System.Thing",
            RawSymbol = "System.Thing",
        }.AsUnresolved(UnresolvedReason.NotInProject);

        var suspects = SuspectRanker.Rank([unresolved], [], Context());

        Assert.Empty(suspects);
    }

    // --- individual signals ------------------------------------------------

    /// <summary>
    /// The two uncommitted-change signals are alternatives, not additions. Firing both
    /// would count the same evidence twice and inflate the top suspect against the
    /// rest.
    /// </summary>
    [Fact]
    public void TheTwoUncommittedSignalsAreMutuallyExclusive()
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs") };
        var evidence = new[] { Evidence("/p/A.cs", hasChanges: true, touchesLine: true) };

        var suspect = Assert.Single(SuspectRanker.Rank(frames, evidence, Context()));

        Assert.Contains(suspect.Signals, s => s.Kind == SignalKind.FailingLineInWorkingDiff);
        Assert.DoesNotContain(suspect.Signals, s => s.Kind == SignalKind.FileHasUncommittedChanges);
        Assert.Equal(SignalWeights.High + SignalWeights.VeryHigh, suspect.Score);
    }

    [Theory]
    [InlineData(-2, true)]    // two hours ago: inside the window
    [InlineData(-23, true)]
    [InlineData(-25, false)]  // just outside
    [InlineData(-200, false)]
    public void CommittedWithin24HoursFiresOnlyInsideTheWindow(int hoursAgo, bool expected)
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs") };
        var evidence = new[] { Evidence("/p/A.cs", lastCommitAt: Now.AddHours(hoursAgo)) };

        var suspect = Assert.Single(SuspectRanker.Rank(frames, evidence, Context()));

        Assert.Equal(expected, suspect.Signals.Any(s => s.Kind == SignalKind.CommittedWithin24Hours));
    }

    /// <summary>
    /// "My code did not change but it broke" is one of the most common real shapes of
    /// a bug, and the one a developer is least likely to check unprompted.
    /// </summary>
    [Fact]
    public void DependencyChangedFiresWhenTheManifestIsNewerThanTheFile()
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs") };
        var evidence = new[] { Evidence("/p/A.cs", lastCommitAt: Now.AddDays(-10)) };

        var fired = Assert.Single(SuspectRanker.Rank(frames, evidence,
            Context(dependencyChangedAt: Now.AddDays(-1))));

        Assert.Contains(fired.Signals, s => s.Kind == SignalKind.DependencyChangedSinceCommit);
    }

    [Fact]
    public void DependencyChangedDoesNotFireWhenTheFileIsNewer()
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs") };
        var evidence = new[] { Evidence("/p/A.cs", lastCommitAt: Now.AddDays(-1)) };

        var suspect = Assert.Single(SuspectRanker.Rank(frames, evidence,
            Context(dependencyChangedAt: Now.AddDays(-10))));

        Assert.DoesNotContain(suspect.Signals, s => s.Kind == SignalKind.DependencyChangedSinceCommit);
    }

    /// <summary>
    /// Only a SOLVED prior occurrence earns the very-high band. Having merely seen an
    /// error before says nothing about where it lives.
    /// </summary>
    [Fact]
    public void SolvedBeforeFiresOnlyForASolvedCase()
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs") };

        var solved = Assert.Single(SuspectRanker.Rank(frames, [], Context(prior: Solved(Now.AddDays(-3)))));
        Assert.Contains(solved.Signals, s => s.Kind == SignalKind.SolvedBeforeInProject);

        var merelySeen = Assert.Single(SuspectRanker.Rank(frames, [], Context(prior: Seen(Now.AddDays(-3)))));
        Assert.DoesNotContain(merelySeen.Signals, s => s.Kind == SignalKind.SolvedBeforeInProject);
    }

    /// <summary>
    /// Every signal carries the sentence a developer reads. "Ranked first because you
    /// edited this line and haven't committed it" is what Principle VII is asking for.
    /// </summary>
    [Fact]
    public void EverySignalCarriesAReadableExplanation()
    {
        var frames = new[] { ResolvedFrame(0, "/p/A.cs") };
        var evidence = new[] { Evidence("/p/A.cs", hasChanges: true, touchesLine: true, lastCommitAt: Now.AddHours(-3)) };

        var suspect = Assert.Single(SuspectRanker.Rank(frames, evidence, Context()));

        Assert.All(suspect.Signals, s => Assert.False(string.IsNullOrWhiteSpace(s.Detail)));
        Assert.Contains(suspect.Signals, s => s.Detail.Contains("have not committed", StringComparison.Ordinal));
    }

    private static PriorOccurrence Solved(DateTimeOffset at) => Prior(at, CaseStatus.Solved);

    private static PriorOccurrence Seen(DateTimeOffset at) => Prior(at, CaseStatus.Analysed);

    private static PriorOccurrence Prior(DateTimeOffset at, CaseStatus status) => new()
    {
        CaseId = 1,
        FirstSeenAt = at,
        LastSeenAt = at,
        OccurrenceCount = 2,
        Status = status,
    };
}
