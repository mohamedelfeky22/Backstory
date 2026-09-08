using System.Globalization;
using System.Text.RegularExpressions;
using Backstory.Domain;

namespace Backstory.Git;

/// <summary>Reads uncommitted changes and decides whether they touch the failing line.</summary>
/// <remarks>
/// Both the working tree and the index are consulted. A developer who has run
/// <c>git add</c> still has uncommitted work, and reporting "no uncommitted changes"
/// because they staged it would be wrong at exactly the moment they are mid-fix.
/// </remarks>
public static partial class WorkingChangeReader
{
    /// <summary>A diff larger than this is truncated. A generated file can be enormous.</summary>
    public const int MaxDiffBytes = 64 * 1024;

    /// <summary>Matches a unified hunk header: @@ -old,count +new,count @@</summary>
    [GeneratedRegex(@"^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@", RegexOptions.Multiline)]
    private static partial Regex HunkHeader();

    public static WorkingChange Read(string repositoryRoot, string absolutePath, int failingLine)
    {
        var unstaged = GitCommand.Run(repositoryRoot,
            ["diff", "--unified=3", "--no-textconv", "--no-ext-diff", "--", absolutePath]);

        var staged = GitCommand.Run(repositoryRoot,
            ["diff", "--cached", "--unified=3", "--no-textconv", "--no-ext-diff", "--", absolutePath]);

        var combined = Combine(
            unstaged.Ok ? unstaged.Stdout : string.Empty,
            staged.Ok ? staged.Stdout : string.Empty);

        var truncated = unstaged.Truncated || staged.Truncated;
        if (combined.Length > MaxDiffBytes)
        {
            combined = combined[..MaxDiffBytes];
            truncated = true;
        }

        return new WorkingChange
        {
            HasChanges = combined.Length > 0,
            TouchesFailingLine = combined.Length > 0 && CoversChangedLine(combined, failingLine),
            Diff = combined,
            DiffTruncated = truncated,
        };
    }

    private static string Combine(string unstaged, string staged)
    {
        if (staged.Length == 0)
        {
            return unstaged;
        }

        if (unstaged.Length == 0)
        {
            return staged;
        }

        return unstaged + "\n" + staged;
    }

    /// <summary>
    /// Whether <paramref name="line"/> is a line the developer actually changed.
    /// </summary>
    /// <remarks>
    /// This is the highest-weight signal in the system, so its precision decides
    /// whether the ranking means anything.
    /// <para>
    /// It walks the hunk body rather than testing the hunk header's span, and the
    /// difference is not pedantic. A hunk carries three lines of context either side,
    /// so header-span matching would report "you changed this line" for any edit
    /// within three lines of it. Section 5.1 lists "that file has uncommitted changes"
    /// and "the failing line itself appears in the uncommitted diff" as separate
    /// signals in different weight bands — High and Very high — and treating context
    /// as a change collapses the two into one, which is precisely the distinction the
    /// top band is paying for.
    /// </para>
    /// <para>
    /// Only added lines count. A context line is code the developer did not touch, and
    /// a removed line no longer exists at that position in the file that ran.
    /// </para>
    /// </remarks>
    internal static bool CoversChangedLine(string diff, int line)
    {
        if (line < 1)
        {
            return false;
        }

        var newLine = 0;

        foreach (var raw in diff.Split('\n'))
        {
            var text = raw.TrimEnd('\r');

            var header = HunkHeader().Match(text);
            if (header.Success)
            {
                newLine = int.TryParse(header.Groups[1].ValueSpan, NumberStyles.None,
                    CultureInfo.InvariantCulture, out var start)
                    ? start
                    : 0;
                continue;
            }

            if (newLine == 0 || text.Length == 0)
            {
                continue;
            }

            switch (text[0])
            {
                case '+':
                    // An added or modified line, at this position in the new file.
                    if (text.StartsWith("+++", StringComparison.Ordinal))
                    {
                        break;      // the file header, not a change
                    }

                    if (newLine == line)
                    {
                        return true;
                    }

                    newLine++;
                    break;

                case '-':
                    // Removed: occupies no position in the new file, so it does not
                    // advance the counter.
                    break;

                case ' ':
                    newLine++;
                    break;

                default:
                    // "\\ No newline at end of file" and anything else: not a line of
                    // the new file.
                    break;
            }
        }

        return false;
    }
}
