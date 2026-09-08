using Backstory.Domain;

namespace Backstory.Ranking;

/// <summary>Decides which of the six signals fired for one frame.</summary>
/// <remarks>
/// The set is closed. FR-013 forbids scoring from anything outside Build Spec Section
/// 5.1, so this class evaluates exactly six conditions and cannot invent a seventh.
/// That constraint is the whole reason the ranking is arguable rather than merely
/// confident: every point of a suspect's score traces to a sentence a developer can
/// read and disagree with.
/// </remarks>
internal static class SignalEvaluator
{
    internal static IReadOnlyList<Signal> Evaluate(Frame frame, GitEvidence? evidence, RankingContext context)
    {
        var signals = new List<Signal>(4);

        // Membership of the project. The weakest signal, and the one that makes a
        // suspect a suspect at all.
        if (frame.Resolved)
        {
            signals.Add(Signal.Of(SignalKind.ResolvesIntoProject, "this frame is in your code"));
        }

        AddWorkingChangeSignals(signals, evidence);
        AddRecentCommitSignal(signals, evidence, context);
        AddDependencySignal(signals, evidence, context);
        AddPriorOccurrenceSignal(signals, context);

        return signals;
    }

    /// <summary>
    /// The two uncommitted-change signals, which Section 5.1 deliberately separates.
    /// </summary>
    /// <remarks>
    /// "The failing line itself appears in the uncommitted diff" is Very high; "that
    /// file has uncommitted changes" is High. They are different claims and only the
    /// stronger one fires when it applies, because reporting both would count the
    /// same evidence twice and inflate the top suspect against the others.
    /// </remarks>
    private static void AddWorkingChangeSignals(List<Signal> signals, GitEvidence? evidence)
    {
        if (evidence?.WorkingChange is not { HasChanges: true } change)
        {
            return;
        }

        if (change.TouchesFailingLine)
        {
            signals.Add(Signal.Of(
                SignalKind.FailingLineInWorkingDiff,
                "you changed this line and have not committed it"));
            return;
        }

        signals.Add(Signal.Of(
            SignalKind.FileHasUncommittedChanges,
            "this file has uncommitted changes, though not on the failing line"));
    }

    private static void AddRecentCommitSignal(List<Signal> signals, GitEvidence? evidence, RankingContext context)
    {
        if (evidence is null)
        {
            return;
        }

        var cutoff = context.Now - context.RecentCommitWindow;

        foreach (var commit in evidence.RecentCommits)
        {
            if (commit.AuthoredAt < cutoff)
            {
                continue;
            }

            signals.Add(Signal.Of(
                SignalKind.CommittedWithin24Hours,
                $"committed {RelativeTime.Describe(commit.AuthoredAt, context.Now)}: {commit.Subject}"));
            return;
        }
    }

    /// <summary>
    /// Something this file depends on changed after the file itself last did.
    /// </summary>
    /// <remarks>
    /// Build Spec Section 5.1 lists this as medium, and it earns the place: "my code
    /// did not change but it broke" is one of the most common real shapes of a bug,
    /// and it is the one a developer is least likely to check themselves.
    /// </remarks>
    private static void AddDependencySignal(List<Signal> signals, GitEvidence? evidence, RankingContext context)
    {
        if (context.DependencyLastChangedAt is not { } dependencyChangedAt)
        {
            return;
        }

        // Compare against this file's most recent commit. With no history at all there
        // is nothing to compare, and claiming the signal would be a guess.
        if (evidence?.RecentCommits is not { Count: > 0 } commits)
        {
            return;
        }

        var fileLastChangedAt = commits[0].AuthoredAt;
        if (dependencyChangedAt <= fileLastChangedAt)
        {
            return;
        }

        signals.Add(Signal.Of(
            SignalKind.DependencyChangedSinceCommit,
            $"a dependency changed {RelativeTime.Describe(dependencyChangedAt, context.Now)}, "
            + "after this file's last commit"));
    }

    private static void AddPriorOccurrenceSignal(List<Signal> signals, RankingContext context)
    {
        if (context.PriorOccurrence is not { Status: CaseStatus.Solved } prior)
        {
            return;
        }

        signals.Add(Signal.Of(
            SignalKind.SolvedBeforeInProject,
            $"this error was solved here before, {RelativeTime.Describe(prior.LastSeenAt, context.Now)}"));
    }
}
