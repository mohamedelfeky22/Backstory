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
        // One read of the whole working diff, split per file, rather than two
        // subprocess spawns each. At the window cap that is fifty spawns saved, and
        // measurement showed spawns were the entire cost of this stage.
        var diffs = WorkingDiffIndex.Read(root);
        var history = CommitHistoryIndex.Read(root, targets.Select(t => t.Path).ToList(), since);

        var stopwatch = Stopwatch.StartNew();
        var evidence = new List<GitEvidence>(targets.Count);
        var notices = new List<CapNotice>();

        var skipped = 0;
        var historyTruncated = 0;
        var diffTruncated = 0;

        foreach (var (path, line) in targets)
        {
            if (stopwatch.Elapsed > options.StageBudget)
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

            var attribution = BlameReader.Read(root, path, line);
            var (commits, moreCommits) = history.For(root, path);
            var change = diffs.For(root, path, line);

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
                Attribution = attribution,
                RecentCommits = commits,
                WorkingChange = change,
            });
        }

        AddNotices(notices, skipped, historyTruncated, diffTruncated);
        return (evidence, notices);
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
