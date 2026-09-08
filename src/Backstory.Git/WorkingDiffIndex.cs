using System.Text;
using Backstory.Domain;

namespace Backstory.Git;

/// <summary>
/// The whole working diff, read once and split by file.
/// </summary>
/// <remarks>
/// Reading the diff per file cost two subprocess spawns each. Measured at 30.8 ms per
/// spawn, that was 1.5 seconds of a 2-second budget for a trace at the 25-frame window
/// cap — and the stage overran at 3,508 ms, so SC-012 failed and deep traces lost
/// evidence to the stage budget.
/// <para>
/// Git will produce the entire working diff in one invocation, and splitting it by the
/// <c>diff --git</c> headers costs nothing. Two spawns replace fifty. The measurement
/// came first: this is an optimisation the numbers asked for, not one that seemed
/// clever.
/// </para>
/// </remarks>
internal sealed class WorkingDiffIndex
{
    private readonly Dictionary<string, string> _byPath;
    private readonly bool _truncated;

    private WorkingDiffIndex(Dictionary<string, string> byPath, bool truncated)
    {
        _byPath = byPath;
        _truncated = truncated;
    }

    /// <summary>Reads the working tree and the index in two invocations, total.</summary>
    internal static WorkingDiffIndex Read(string repositoryRoot)
    {
        // --no-textconv for the same reason blame uses it: a diff of a rendering is
        // not a diff of the file the trace's line numbers refer to.
        var unstaged = GitCommand.Run(repositoryRoot, ["diff", "--unified=3", "--no-textconv", "--no-ext-diff"]);
        var staged = GitCommand.Run(repositoryRoot, ["diff", "--cached", "--unified=3", "--no-textconv", "--no-ext-diff"]);

        var byPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        Split(unstaged.Ok ? unstaged.Stdout : string.Empty, byPath);
        Split(staged.Ok ? staged.Stdout : string.Empty, byPath);

        return new WorkingDiffIndex(byPath, unstaged.Truncated || staged.Truncated);
    }

    /// <summary>The change for one file, or a clean result when it has none.</summary>
    internal WorkingChange For(string repositoryRoot, string absolutePath, int failingLine)
    {
        var relative = Path.GetRelativePath(repositoryRoot, absolutePath).Replace('\\', '/');

        if (!_byPath.TryGetValue(relative, out var diff) || diff.Length == 0)
        {
            return new WorkingChange
            {
                HasChanges = false,
                TouchesFailingLine = false,
                Diff = string.Empty,
                DiffTruncated = false,
            };
        }

        var truncated = _truncated;
        if (diff.Length > WorkingChangeReader.MaxDiffBytes)
        {
            diff = diff[..WorkingChangeReader.MaxDiffBytes];
            truncated = true;
        }

        return new WorkingChange
        {
            HasChanges = true,
            TouchesFailingLine = WorkingChangeReader.CoversChangedLine(diff, failingLine),
            Diff = diff,
            DiffTruncated = truncated,
        };
    }

    /// <summary>
    /// Splits a combined diff into per-file sections.
    /// </summary>
    /// <remarks>
    /// Sections begin at a <c>diff --git a/&lt;path&gt; b/&lt;path&gt;</c> header. The
    /// b-side path is used, because it names the file as it now exists — which is the
    /// file the trace's line numbers refer to.
    /// <para>
    /// Staged and unstaged diffs for the same file are concatenated rather than one
    /// replacing the other: a developer who has staged half a fix still has both
    /// halves uncommitted, and showing only one would misreport what changed.
    /// </para>
    /// </remarks>
    private static void Split(string combined, Dictionary<string, string> byPath)
    {
        if (combined.Length == 0)
        {
            return;
        }

        string? current = null;
        var section = new StringBuilder();

        foreach (var raw in combined.Split('\n'))
        {
            var line = raw.TrimEnd('\r');

            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Flush(byPath, current, section);
                current = ParseBSidePath(line);
                section.Clear();
            }

            if (current is not null)
            {
                section.Append(line).Append('\n');
            }
        }

        Flush(byPath, current, section);
    }

    private static void Flush(Dictionary<string, string> byPath, string? path, StringBuilder section)
    {
        if (path is null || section.Length == 0)
        {
            return;
        }

        byPath[path] = byPath.TryGetValue(path, out var existing)
            ? existing + "\n" + section
            : section.ToString();
    }

    /// <summary>Extracts the b-side path from a "diff --git a/x b/x" header.</summary>
    private static string? ParseBSidePath(string header)
    {
        var marker = header.LastIndexOf(" b/", StringComparison.Ordinal);
        return marker < 0 ? null : header[(marker + 3)..].Trim();
    }
}
