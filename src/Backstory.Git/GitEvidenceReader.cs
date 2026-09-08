using System.Diagnostics;
using Backstory.Domain;

namespace Backstory.Git;

/// <summary>Options for gathering Git evidence.</summary>
public sealed record GitEvidenceOptions
{
    /// <summary>The instant the analysis is being run at. An input, never a clock read.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>How far back to look for commits. Build Spec 5.1 default is 7 days.</summary>
    public TimeSpan RecencyWindow { get; init; } = TimeSpan.FromDays(7);

    /// <summary>The default budget for the whole Git stage across every file.</summary>
    public static readonly TimeSpan DefaultStageBudget = TimeSpan.FromSeconds(2);

    /// <summary>Budget for the whole Git stage across every file.</summary>
    public TimeSpan StageBudget { get; init; } = DefaultStageBudget;
}

/// <summary>Gathers Git evidence for the implicated files.</summary>
public static class GitEvidenceReader
{
    /// <summary>
    /// Reads evidence for each path, stopping when the stage budget is spent.
    /// </summary>
    /// <remarks>
    /// Files already read keep their evidence; the rest are marked TimedOut with a
    /// reason. A partial answer that says it is partial is more use than no answer,
    /// and far more use than a slow one — a developer waiting on Backstory is a
    /// developer already waiting on something else.
    /// <para>
    /// Notices are returned rather than a flag, because a flag is easy to drop. All
    /// three Git bounds - the stage budget, the commit cap and the diff cap - were
    /// firing silently precisely because each was signalled by a boolean that the
    /// caller discarded. FR-009 requires a bound that fires to say so, and returning
    /// the notice itself makes ignoring one an act rather than an omission.
    /// </para>
    /// </remarks>
    public static (IReadOnlyList<GitEvidence> Evidence, IReadOnlyList<CapNotice> Notices) Read(
        string projectRoot,
        IReadOnlyList<(string Path, int Line)> targets,
        GitEvidenceOptions options)
    {
        var probe = GitProbe.Probe(projectRoot);

        if (!probe.IsWorkTree)
        {
            // Every target gets the same explanation rather than silently getting
            // nothing.
            var unavailable = targets
                .Select(t => new GitEvidence
                {
                    Path = t.Path,
                    Availability = probe.Availability,
                    Reason = probe.Reason,
                })
                .ToList();

            return (unavailable, []);
        }

        var root = probe.RepositoryRoot!;
        var since = options.Now - options.RecencyWindow;

        // The clock starts here, not after the two reads below. They are part of the
        // stage and can be the slow part of it on a large repository, so excluding
        // them would have made the budget measure less than it promised.
        var stopwatch = Stopwatch.StartNew();

        // One read of the whole working diff, split per file, rather than two
        // subprocess spawns each. At the window cap that is fifty spawns saved, and
        // measurement showed spawns were the entire cost of this stage.
        var diffs = WorkingDiffIndex.Read(root);
        var history = CommitHistoryIndex.Read(root, targets.Select(t => t.Path).ToList(), since);

        var blames = Blame(root, targets, stopwatch, options.StageBudget);

        var evidence = new List<GitEvidence>(targets.Count);
        var notices = new List<CapNotice>();

        var skipped = 0;
        var historyTruncated = 0;
        var diffTruncated = 0;

        for (var i = 0; i < targets.Count; i++)
        {
            var (path, line) = targets[i];

            if (blames[i] is not { } blame)
            {
                skipped++;
                evidence.Add(new GitEvidence
                {
                    Path = path,
                    Availability = GitAvailability.TimedOut,
                    Reason = "the git stage exceeded its time budget before reaching this file",
                });
                continue;
            }

            var (commits, moreCommits) = history.For(root, path);
            var change = diffs.For(root, path, line);

            if (blame.Attribution is null && commits.Count == 0 && !change.HasChanges)
            {
                // Git answered nothing at all about this file. Reporting that as
                // "available" would make an untracked file look like a file nobody has
                // touched in a week, which is the confusion GitAvailability exists to
                // prevent. Anything Git *did* say keeps its record below, unchanged:
                // this branch is only for a genuinely empty answer.
                var (availability, reason) = ExplainSilence(probe.HasCommits, blame.Outcome);

                evidence.Add(new GitEvidence
                {
                    Path = path,
                    Availability = availability,
                    Reason = reason,
                });

                continue;
            }

            if (moreCommits)
            {
                historyTruncated++;
            }

            if (change.DiffTruncated)
            {
                diffTruncated++;
            }

            evidence.Add(new GitEvidence
            {
                Path = path,
                Availability = GitAvailability.Available,
                Attribution = blame.Attribution,
                RecentCommits = commits,
                WorkingChange = change,
            });
        }

        AddNotices(notices, skipped, historyTruncated, diffTruncated);
        return (evidence, notices);
    }

    /// <summary>
    /// Attributes every failing line, several at a time.
    /// </summary>
    /// <remarks>
    /// Blame is the one query here that cannot be batched: attributing a single line
    /// is inherently per-file-per-line, so it stayed at one subprocess spawn each when
    /// the diff and history reads were folded into one apiece. That left it as the
    /// whole remaining cost of the stage, and a spawn on Windows is tens of
    /// milliseconds — measured at 43 ms on one machine and 61 ms on the same machine
    /// under load. At the 25-frame window cap the difference decided whether SC-012
    /// was met, which is not a property that should depend on what else the developer
    /// has running.
    /// <para>
    /// A spawn is almost entirely waiting, so running several at once costs little and
    /// saves most of the wall clock. Concurrency is deliberately structured in ordered
    /// waves rather than as one unordered fan-out: if the budget runs out it is always
    /// a suffix of the targets that goes unattributed, exactly as it was when this ran
    /// one file at a time. Which files lose evidence stays a function of their order,
    /// not of which thread happened to finish first.
    /// </para>
    /// </remarks>
    private static BlameResult?[] Blame(
        string root,
        IReadOnlyList<(string Path, int Line)> targets,
        Stopwatch stopwatch,
        TimeSpan budget)
    {
        // Fixed rather than taken from the processor count: the wave boundary decides
        // where a spent budget cuts, and that should not differ between two developers
        // looking at the same repository.
        const int Concurrency = 8;

        var blames = new BlameResult?[targets.Count];

        for (var start = 0; start < targets.Count; start += Concurrency)
        {
            if (stopwatch.Elapsed > budget)
            {
                break;
            }

            var end = Math.Min(start + Concurrency, targets.Count);

            Parallel.For(start, end, i =>
            {
                blames[i] = BlameReader.Read(root, targets[i].Path, targets[i].Line);
            });
        }

        return blames;
    }

    /// <summary>
    /// Names the reason Git had nothing to say about a file.
    /// </summary>
    /// <remarks>
    /// Three causes, and a developer acts differently on each: a repository with no
    /// commits means there is no history to consult yet, an untracked file means the
    /// evidence would appear after a <c>git add</c>, and a timeout means it is there
    /// and we stopped looking. The last of the three is the only one that is our
    /// fault, and lumping them together would hide it.
    /// </remarks>
    private static (GitAvailability Availability, string Reason) ExplainSilence(
        bool repositoryHasCommits, GitOutcome outcome)
    {
        if (outcome == GitOutcome.TimedOut)
        {
            return (GitAvailability.TimedOut, "git did not respond within the time budget");
        }

        if (outcome == GitOutcome.GitNotFound)
        {
            return (GitAvailability.GitNotFound, "the git binary could not be started");
        }

        if (!repositoryHasCommits)
        {
            return (GitAvailability.QueryFailed, "this repository has no commits yet, so there is no history to read");
        }

        return (GitAvailability.QueryFailed,
            "git has nothing recorded for this file: it is not tracked, or the failing line is outside it");
    }

    /// <summary>
    /// Turns each bound that fired into a notice a developer will see.
    /// </summary>
    /// <remarks>
    /// Aggregated per bound rather than per file: twenty notices saying the same thing
    /// would bury the analysis they are attached to, which is the failure the caps
    /// themselves exist to prevent.
    /// </remarks>
    private static void AddNotices(List<CapNotice> notices, int skipped, int historyTruncated, int diffTruncated)
    {
        if (skipped > 0)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.GitStageBudget,
                Limit = (long)GitEvidenceOptions.DefaultStageBudget.TotalMilliseconds,
                Detail = $"git evidence was not gathered for {skipped} file(s): the git stage ran out of time",
            });
        }

        if (historyTruncated > 0)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.CommitHistory,
                Limit = HistoryReader.MaxCommits,
                Detail = $"commit history was capped at {HistoryReader.MaxCommits} for {historyTruncated} file(s); "
                       + "older commits in the window are not shown",
            });
        }

        if (diffTruncated > 0)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.DiffSize,
                Limit = WorkingChangeReader.MaxDiffBytes,
                Detail = $"the uncommitted diff was truncated for {diffTruncated} file(s) at "
                       + $"{WorkingChangeReader.MaxDiffBytes / 1024} KB",
            });
        }
    }
}
