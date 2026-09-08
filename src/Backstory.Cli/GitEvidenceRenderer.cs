using System.Globalization;
using System.Text;
using Backstory.Domain;

namespace Backstory.Cli;

/// <summary>Renders what Git knows about the implicated files.</summary>
/// <remarks>
/// Build Spec 7.3 asks for the uncommitted diff to be visually prominent when it
/// exists, because it is very often the entire answer. This renderer puts the
/// attribution sentence first — "you changed this line 6 minutes ago and have not
/// committed it" — since that single sentence is the moment Section 3.3 calls the
/// product demo.
/// </remarks>
internal static class GitEvidenceRenderer
{
    internal static void Write(
        StringBuilder builder, AnalysisResult result, DateTimeOffset now, bool gitSkipped = false)
    {
        if (gitSkipped)
        {
            // The developer asked for this, but silence would still be the wrong
            // answer: an alias or a script carrying --no-git is exactly the case where
            // "nothing changed recently" and "we did not look" are indistinguishable.
            builder.AppendLine("RECENT CHANGE");
            builder.AppendLine();
            builder.AppendLine("  (git evidence was skipped: --no-git)");
            builder.AppendLine();
            return;
        }

        if (result.GitEvidence.Count == 0)
        {
            return;
        }

        builder.AppendLine("RECENT CHANGE");
        builder.AppendLine();

        foreach (var evidence in result.GitEvidence)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  {evidence.Path}");

            if (evidence.Availability != GitAvailability.Available)
            {
                // An absence is stated, never left as an empty section.
                builder.AppendLine(CultureInfo.InvariantCulture, $"    (no git evidence: {evidence.Reason})");
                builder.AppendLine();
                continue;
            }

            WriteAttribution(builder, evidence, now);
            WriteWorkingChange(builder, evidence);
            WriteRecentCommits(builder, evidence);
            builder.AppendLine();
        }
    }

    private static void WriteAttribution(StringBuilder builder, GitEvidence evidence, DateTimeOffset now)
    {
        if (evidence.Attribution is not { } attribution)
        {
            return;
        }

        if (attribution.IsUncommitted)
        {
            builder.AppendLine("    This line is not committed. It is your working copy.");
            return;
        }

        // Absent only if Git named a commit but no author time, which it should never
        // do. Saying so beats printing the epoch.
        var when = attribution.AuthoredAt is { } authoredAt ? Ago(now - authoredAt) : "at an unrecorded time";

        builder.AppendLine(CultureInfo.InvariantCulture,
            $"    Last changed by {attribution.Author}, {when} ({attribution.Commit})");

        if (attribution.Summary.Length > 0)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"      {attribution.Summary}");
        }
    }

    private static void WriteWorkingChange(StringBuilder builder, GitEvidence evidence)
    {
        if (evidence.WorkingChange is not { HasChanges: true } change)
        {
            return;
        }

        builder.AppendLine(change.TouchesFailingLine
            ? "    >> UNCOMMITTED CHANGES TOUCH THE FAILING LINE"
            : "    Uncommitted changes in this file (not on the failing line)");

        foreach (var line in change.Diff.Split('\n'))
        {
            if (line.Length > 0)
            {
                builder.Append("      ").AppendLine(line.TrimEnd('\r'));
            }
        }

        if (change.DiffTruncated)
        {
            builder.AppendLine("      (diff truncated)");
        }
    }

    private static void WriteRecentCommits(StringBuilder builder, GitEvidence evidence)
    {
        if (evidence.RecentCommits.Count == 0)
        {
            return;
        }

        builder.AppendLine("    Recent commits:");
        foreach (var commit in evidence.RecentCommits)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"      {commit.Commit}  {commit.AuthoredAt:yyyy-MM-dd}  {commit.Subject}");
        }
    }

    /// <summary>
    /// A human phrase for an elapsed span.
    /// </summary>
    /// <remarks>
    /// Rendered text only, never the JSON document. "6 minutes ago" is exactly what
    /// makes the demo land, and exactly what would break byte-identical output if it
    /// reached a machine-readable field — so absolute timestamps go to JSON and
    /// phrases like this stay here.
    /// </remarks>
    private static string Ago(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            return "just now";
        }

        return elapsed switch
        {
            { TotalMinutes: < 1 } => "moments ago",
            { TotalMinutes: < 60 } => Plural((int)elapsed.TotalMinutes, "minute"),
            { TotalHours: < 24 } => Plural((int)elapsed.TotalHours, "hour"),
            { TotalDays: < 31 } => Plural((int)elapsed.TotalDays, "day"),
            _ => "over a month ago",
        };
    }

    private static string Plural(int amount, string unit) =>
        amount == 1 ? $"1 {unit} ago" : $"{amount} {unit}s ago";
}
