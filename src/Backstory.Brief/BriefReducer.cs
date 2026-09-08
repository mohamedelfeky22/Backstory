using System.Globalization;
using System.Text;
using Backstory.Domain;

namespace Backstory.Brief;

/// <summary>One step of budget reduction.</summary>
internal readonly record struct ReductionStep(Reduction Reduction, Func<BriefDetail, BriefDetail> Apply);

/// <summary>Decides what leaves the brief when it will not fit.</summary>
/// <remarks>
/// The order is the reverse of Build Spec 6.2's importance ordering, so the first
/// thing dropped is the least useful. The failing line's own diff hunk survives until
/// nearly last because it is the evidence behind the highest-weight signal — dropping
/// it would remove the reason the top suspect is the top suspect.
/// <para>
/// Truncating the tail would be cheaper and worse: it drops whatever happens to be
/// last rather than whatever matters least.
/// </para>
/// </remarks>
internal static class BriefReducer
{
    internal static IEnumerable<ReductionStep> Steps(BriefInput input)
    {
        // 1. Source windows for all but the top suspect. Expensive, and the ranking
        //    already says which one to read.
        yield return new ReductionStep(
            new Reduction
            {
                What = ReductionKind.SourceWindows,
                Detail = "source for lower-ranked suspects",
            },
            detail => detail.MaxSourceWindows <= 1 ? detail : detail with { MaxSourceWindows = 1 });

        // 2. Commit history. Useful context, not evidence of cause.
        yield return new ReductionStep(
            new Reduction
            {
                What = ReductionKind.RecentCommits,
                Detail = "recent commit history",
            },
            detail => !detail.IncludeRecentCommits ? detail : detail with { IncludeRecentCommits = false });

        // 3. The working diff, keeping the hunk that covers the failing line.
        yield return new ReductionStep(
            new Reduction
            {
                What = ReductionKind.WorkingDiff,
                Detail = "uncommitted diff beyond the failing hunk",
            },
            detail => detail.WorkingDiffFailingHunkOnly ? detail : detail with { WorkingDiffFailingHunkOnly = true });

        // 4. Suspects below the top three.
        yield return new ReductionStep(
            new Reduction
            {
                What = ReductionKind.LowRankedSuspects,
                Detail = "suspects ranked below third",
            },
            detail => detail.MaxSuspects <= 3 ? detail : detail with { MaxSuspects = 3 });

        // 5. The raw captured text. Last, because the parsed form above already
        //    carries everything it says.
        yield return new ReductionStep(
            new Reduction
            {
                What = ReductionKind.RawInput,
                Detail = "the raw captured output",
            },
            detail => !detail.IncludeRawInput ? detail : detail with { IncludeRawInput = false });

        // 6. Everything but the top suspect. The last thing that can go while the
        //    brief still says anything at all.
        yield return new ReductionStep(
            new Reduction
            {
                What = ReductionKind.LowRankedSuspects,
                Detail = "all suspects except the highest-scoring",
            },
            detail => detail.MaxSuspects <= 1 ? detail : detail with { MaxSuspects = 1 });
    }

    /// <summary>
    /// Keeps only the hunk covering <paramref name="failingLine"/>.
    /// </summary>
    /// <remarks>
    /// That hunk is the evidence behind the very-high signal, so it is worth keeping
    /// when the rest of the diff is not. Falls back to the whole diff when no hunk
    /// covers the line, because a partial answer is better than an empty one.
    /// </remarks>
    internal static string FailingHunkOnly(string diff, int failingLine)
    {
        if (failingLine < 1 || diff.Length == 0)
        {
            return diff;
        }

        var builder = new StringBuilder();
        var newLine = 0;
        var keeping = false;
        var kept = false;

        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                var header = ParseHunkStart(line);
                if (header is null)
                {
                    continue;
                }

                newLine = header.Value;
                keeping = false;

                // Look ahead is unnecessary: the hunk is kept if the failing line
                // falls anywhere in the span it covers, which the walk below decides.
                builder.AppendLine(line);
                keeping = true;
                continue;
            }

            if (!keeping || line.Length == 0)
            {
                continue;
            }

            builder.AppendLine(line);

            if (line[0] is '+' or ' ')
            {
                if (newLine == failingLine)
                {
                    kept = true;
                }

                newLine++;
            }
        }

        return kept ? builder.ToString() : diff;
    }

    private static int? ParseHunkStart(string header)
    {
        var plus = header.IndexOf('+', StringComparison.Ordinal);
        if (plus < 0)
        {
            return null;
        }

        var end = plus + 1;
        while (end < header.Length && char.IsAsciiDigit(header[end]))
        {
            end++;
        }

        return int.TryParse(header.AsSpan(plus + 1, end - plus - 1), NumberStyles.None,
            CultureInfo.InvariantCulture, out var start)
            ? start
            : null;
    }
}
