using System.Globalization;
using Backstory.Domain;

namespace Backstory.Git;

/// <summary>What blame found, and how the query ended when it found nothing.</summary>
/// <remarks>
/// The outcome is carried because "no attribution" has several causes that mean very
/// different things to a developer - an untracked file, a repository with no commits,
/// a timeout - and a bare null cannot tell them apart. Principle VII makes that
/// distinction the caller's to state rather than to lose.
/// </remarks>
public readonly record struct BlameResult(LineAttribution? Attribution, GitOutcome Outcome);

/// <summary>Attributes a single line to the commit that last changed it.</summary>
/// <remarks>
/// Uses <c>--line-porcelain</c> rather than the default output, which is a
/// human-formatted column layout that varies with terminal width and with
/// <c>blame.dateFormat</c>. Porcelain is a stable key-value block per line.
/// <para>
/// Blame is restricted to the one failing line with <c>-L n,n</c> rather than blaming
/// the file and selecting afterwards. On a large file that is the difference between
/// milliseconds and seconds.
/// </para>
/// </remarks>
public static class BlameReader
{
    /// <summary>Git attributes an uncommitted line to the all-zero commit.</summary>
    private const string UncommittedCommit = "0000000000000000000000000000000000000000";

    public static BlameResult Read(string repositoryRoot, string absolutePath, int line)
    {
        if (line < 1)
        {
            return new BlameResult(null, GitOutcome.Failed);
        }

        var result = GitCommand.Run(repositoryRoot,
        [
            "blame",
            "--line-porcelain",

            // A textconv driver would blame a rendering of the file rather than the
            // file, and the line numbers would not be the ones in the trace.
            "--no-textconv",
            "-L", $"{line},{line}",
            "--", absolutePath,
        ]);

        return new BlameResult(result.Ok ? Parse(result.Stdout) : null, result.Outcome);
    }

    /// <summary>
    /// Porcelain emits the commit on the first line, then key-value pairs, then the
    /// source line prefixed with a tab.
    /// </summary>
    private static LineAttribution? Parse(string porcelain)
    {
        if (porcelain.Length == 0)
        {
            return null;
        }

        string? commit = null, author = null, summary = null;
        DateTimeOffset authoredAt = default;

        foreach (var raw in porcelain.Split('\n'))
        {
            var text = raw.TrimEnd('\r');

            if (commit is null && text.Length >= 40)
            {
                commit = text[..40];
                continue;
            }

            if (text.StartsWith("author ", StringComparison.Ordinal))
            {
                author = text["author ".Length..];
            }
            else if (text.StartsWith("author-time ", StringComparison.Ordinal) &&
                     long.TryParse(text["author-time ".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var unix))
            {
                authoredAt = DateTimeOffset.FromUnixTimeSeconds(unix);
            }
            else if (text.StartsWith("summary ", StringComparison.Ordinal))
            {
                summary = text["summary ".Length..];
            }
        }

        if (commit is null)
        {
            return null;
        }

        var uncommitted = commit == UncommittedCommit;

        return new LineAttribution
        {
            Commit = uncommitted ? "uncommitted" : commit[..Math.Min(8, commit.Length)],
            Author = author ?? "unknown",
            // Git reports the current time for an uncommitted line, which would make
            // two runs a second apart disagree.
            AuthoredAt = uncommitted ? null : authoredAt,
            Summary = summary ?? string.Empty,
            IsUncommitted = uncommitted,
        };
    }
}
