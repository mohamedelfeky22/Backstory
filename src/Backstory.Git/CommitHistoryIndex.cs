using System.Globalization;
using Backstory.Domain;

namespace Backstory.Git;

/// <summary>
/// Recent history for every implicated file, read in one invocation.
/// </summary>
/// <remarks>
/// The companion to <see cref="WorkingDiffIndex"/>, and for the same reason: one
/// subprocess spawn per file was the entire cost of this stage. Measurement put a
/// spawn at 30-43 ms, and at the 25-frame window cap the stage ran 3.5 seconds against
/// a 2-second budget.
/// <para>
/// <c>git log --name-only</c> over all the paths at once returns every commit touching
/// any of them, along with which files each touched, so one invocation answers what
/// twenty-five did. Blame is the only per-file query left, because attributing a
/// single line is inherently per-file-per-line.
/// </para>
/// </remarks>
internal sealed class CommitHistoryIndex
{
    /// <summary>Record separator, so a commit subject cannot be mistaken for a filename.</summary>
    private const char RecordSeparator = '';

    private const char FieldSeparator = '';

    private readonly Dictionary<string, List<CommitSummary>> _byPath;

    private CommitHistoryIndex(Dictionary<string, List<CommitSummary>> byPath) => _byPath = byPath;

    /// <summary>Reads history for every path in one invocation.</summary>
    internal static CommitHistoryIndex Read(
        string repositoryRoot, IReadOnlyList<string> absolutePaths, DateTimeOffset since)
    {
        var byPath = new Dictionary<string, List<CommitSummary>>(StringComparer.OrdinalIgnoreCase);

        if (absolutePaths.Count == 0)
        {
            return new CommitHistoryIndex(byPath);
        }

        var arguments = new List<string>
        {
            "log",
            $"--since={since.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}",
            $"--format={RecordSeparator}%h{FieldSeparator}%an{FieldSeparator}%aI{FieldSeparator}%s",
            "--name-only",

            // Without this a merge commit lists no files, and a file whose only recent
            // change arrived through a merge would look untouched.
            "-m",
            "--first-parent",
            "--",
        };

        arguments.AddRange(absolutePaths);

        var result = GitCommand.Run(repositoryRoot, arguments);
        if (result.Ok)
        {
            Parse(result.Stdout, byPath);
        }

        return new CommitHistoryIndex(byPath);
    }

    /// <summary>Commits touching one file, newest first, capped.</summary>
    internal (IReadOnlyList<CommitSummary> Commits, bool Truncated) For(
        string repositoryRoot, string absolutePath)
    {
        var relative = Path.GetRelativePath(repositoryRoot, absolutePath).Replace('\\', '/');

        if (!_byPath.TryGetValue(relative, out var commits))
        {
            return ([], false);
        }

        return commits.Count > HistoryReader.MaxCommits
            ? (commits[..HistoryReader.MaxCommits], true)
            : (commits, false);
    }

    /// <summary>
    /// Parses the record-separated log into per-file lists.
    /// </summary>
    /// <remarks>
    /// Each record is a commit followed by the paths it touched. Git emits them newest
    /// first, so appending preserves that order without a sort.
    /// </remarks>
    private static void Parse(string output, Dictionary<string, List<CommitSummary>> byPath)
    {
        foreach (var record in output.Split(RecordSeparator))
        {
            if (record.Length == 0)
            {
                continue;
            }

            var lines = record.Split('\n');
            var fields = lines[0].TrimEnd('\r').Split(FieldSeparator);

            if (fields.Length < 4 ||
                !DateTimeOffset.TryParse(fields[2], CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var authoredAt))
            {
                continue;
            }

            var commit = new CommitSummary
            {
                Commit = fields[0],
                Author = fields[1],
                AuthoredAt = authoredAt,
                Subject = fields[3],
            };

            foreach (var raw in lines.Skip(1))
            {
                var path = raw.TrimEnd('\r').Trim();
                if (path.Length == 0)
                {
                    continue;
                }

                if (!byPath.TryGetValue(path, out var list))
                {
                    list = [];
                    byPath[path] = list;
                }

                // A commit can appear once per path it touched; -m can also repeat a
                // commit across parents.
                if (list.Count == 0 || list[^1].Commit != commit.Commit)
                {
                    list.Add(commit);
                }
            }
        }
    }
}
