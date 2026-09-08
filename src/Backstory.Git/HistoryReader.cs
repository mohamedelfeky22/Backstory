using System.Globalization;
using Backstory.Domain;

namespace Backstory.Git;

/// <summary>Lists commits touching a file inside a recency window.</summary>
public static class HistoryReader
{
    /// <summary>
    /// Caps the list. A file under active development can have hundreds of commits in
    /// a week, and a suspect list that reported all of them would bury the answer.
    /// </summary>
    public const int MaxCommits = 20;

    private const string Format = "--format=%h%x1f%an%x1f%aI%x1f%s";

    /// <summary>
    /// Reads commits touching <paramref name="absolutePath"/> since
    /// <paramref name="since"/>, newest first.
    /// </summary>
    /// <remarks>
    /// The window is computed from the supplied instant rather than from a clock read
    /// here, which is what keeps the analysis deterministic (FR-035).
    /// </remarks>
    public static (IReadOnlyList<CommitSummary> Commits, bool Truncated) Read(
        string repositoryRoot, string absolutePath, DateTimeOffset since)
    {
        var result = GitCommand.Run(repositoryRoot,
        [
            "log",
            $"--since={since.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}",
            $"--max-count={MaxCommits + 1}",
            Format,
            "--no-patch",
            "--", absolutePath,
        ]);

        if (!result.Ok)
        {
            return ([], false);
        }

        var commits = new List<CommitSummary>();

        foreach (var raw in result.Stdout.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            // Unit separator, so a commit subject containing any printable character
            // cannot split the record.
            var parts = line.Split('\u001f');
            if (parts.Length < 4)
            {
                continue;
            }

            if (!DateTimeOffset.TryParse(parts[2], CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var authoredAt))
            {
                continue;
            }

            commits.Add(new CommitSummary
            {
                Commit = parts[0],
                Author = parts[1],
                AuthoredAt = authoredAt,
                Subject = parts[3],
            });
        }

        var truncated = commits.Count > MaxCommits;
        if (truncated)
        {
            commits = commits[..MaxCommits];
        }

        return (commits, truncated);
    }
}
