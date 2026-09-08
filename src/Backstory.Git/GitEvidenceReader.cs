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

    /// <summary>Budget for the whole Git stage across every file.</summary>
    public TimeSpan StageBudget { get; init; } = TimeSpan.FromSeconds(2);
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
    /// </remarks>
    public static (IReadOnlyList<GitEvidence> Evidence, bool BudgetExhausted) Read(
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

            return (unavailable, false);
        }

        var root = probe.RepositoryRoot!;
        var since = options.Now - options.RecencyWindow;
        var stopwatch = Stopwatch.StartNew();
        var evidence = new List<GitEvidence>(targets.Count);
        var exhausted = false;

        foreach (var (path, line) in targets)
        {
            if (stopwatch.Elapsed > options.StageBudget)
            {
                exhausted = true;
                evidence.Add(new GitEvidence
                {
                    Path = path,
                    Availability = GitAvailability.TimedOut,
                    Reason = "the git stage exceeded its time budget before reaching this file",
                });
                continue;
            }

            var attribution = BlameReader.Read(root, path, line);
            var (commits, _) = HistoryReader.Read(root, path, since);
            var change = WorkingChangeReader.Read(root, path, line);

            evidence.Add(new GitEvidence
            {
                Path = path,
                Availability = GitAvailability.Available,
                Attribution = attribution,
                RecentCommits = commits,
                WorkingChange = change,
            });
        }

        return (evidence, exhausted);
    }
}
