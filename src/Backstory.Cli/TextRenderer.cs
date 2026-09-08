using System.Globalization;
using System.Text;
using Backstory.Domain;

namespace Backstory.Cli;

/// <summary>Writes the human-readable analysis.</summary>
/// <remarks>
/// The shape is fixed by contracts/cli.md, but unlike the JSON document this is not
/// a parsing target and may change between builds.
/// <para>
/// The one rule that is not cosmetic: every frame is accounted for. Resolved frames
/// plus the per-reason unresolved counts equal the total, so a frame can never
/// quietly disappear from the output (Principle VII).
/// </para>
/// </remarks>
internal static class TextRenderer
{
    /// <summary>Namespaces that are almost never the developer's code.</summary>
    /// <remarks>
    /// Display grouping only. This heuristic may never override a successful
    /// resolution: if a frame resolved to a file inside the project it is user code,
    /// whatever its namespace says.
    /// </remarks>
    private static readonly string[] FrameworkPrefixes =
    [
        "System.", "Microsoft.", "Internal.", "Newtonsoft.",
        "Serilog.", "AutoMapper.", "MediatR.", "Polly.",
        "NUnit.", "Xunit.", "MSTest.", "Moq.",
    ];

    internal static void Write(
        TextWriter output, AnalysisResult result, DateTimeOffset now, bool gitSkipped = false)
    {
        var builder = new StringBuilder();

        WriteSeenBefore(builder, result, now);
        WriteError(builder, result.Error);

        if (result.Suspects.Count > 0)
        {
            WriteRankedSuspects(builder, result);
        }
        else
        {
            WriteSuspects(builder, result);
        }

        GitEvidenceRenderer.Write(builder, result, now, gitSkipped);
        WriteUnresolved(builder, result);
        WriteNotices(builder, result);
        WriteRedaction(builder, result.Redaction);

        output.Write(builder.ToString());
    }

    /// <summary>
    /// The banner Build Spec Section 9 asks for, above everything else.
    /// </summary>
    /// <remarks>
    /// It goes first because it changes what the reader does next. A developer who
    /// learns they have solved this before will go looking for what they did, and
    /// learning it after reading the whole analysis is learning it too late.
    /// </remarks>
    private static void WriteSeenBefore(StringBuilder builder, AnalysisResult result, DateTimeOffset now)
    {
        if (result.MemoryUnavailable is { Length: > 0 } reason)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"(case memory unavailable, so this error was neither recalled nor recorded: {reason})");
            builder.AppendLine();
        }

        if (result.PriorOccurrence is not { } prior)
        {
            return;
        }

        var status = prior.Status == CaseStatus.Solved ? ", and marked SOLVED" : string.Empty;

        builder.AppendLine(CultureInfo.InvariantCulture,
            $"SEEN BEFORE  this error was recorded here on {prior.FirstSeenAt:yyyy-MM-dd}, "
            + $"last seen {RelativeTime.Describe(prior.LastSeenAt, now)}{status}. "
            + $"{prior.OccurrenceCount} occurrence(s).");
        builder.AppendLine();
    }

    private static void WriteError(StringBuilder builder, CapturedError? error)
    {
        if (error is null)
        {
            return;
        }

        builder.AppendLine(error.Type);
        if (error.Message.Length > 0)
        {
            builder.Append("  ").AppendLine(error.Message);
        }

        var depth = 0;
        for (var inner = error.Inner; inner is not null && depth < Limits.MaxErrorChainDepth; inner = inner.Inner, depth++)
        {
            builder.Append("  caused by ").Append(inner.Type).Append(": ").AppendLine(inner.Message);
        }

        builder.AppendLine();
    }

    /// <summary>
    /// Ranked suspects, each showing the signals that placed it.
    /// </summary>
    /// <remarks>
    /// The signals are the point, not decoration. "Ranked first because you edited
    /// this line and haven't committed it" is a claim a developer can immediately
    /// agree or disagree with; a bare ordering is one they can only accept. Showing
    /// the weights lets them check the total against the parts by eye.
    /// </remarks>
    private static void WriteRankedSuspects(StringBuilder builder, AnalysisResult result)
    {
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"SUSPECTS  {result.ResolvedCount} of {result.Frames.Count} frames resolved into this project");
        builder.AppendLine();

        var windows = new Dictionary<int, CodeWindow>();
        foreach (var window in result.Windows)
        {
            windows[window.FrameOrdinal] = window;
        }

        foreach (var suspect in result.Suspects)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"{suspect.Rank}. {suspect.Symbol}   [score {suspect.Score}]");
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"   {suspect.Path}:{suspect.Line}");

            foreach (var signal in suspect.Signals)
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"   - {signal.Detail} (+{signal.Weight})");
            }

            if (windows.TryGetValue(suspect.FrameOrdinal, out var codeWindow))
            {
                builder.AppendLine();
                WriteWindow(builder, codeWindow);
            }

            builder.AppendLine();
        }
    }

    private static void WriteSuspects(StringBuilder builder, AnalysisResult result)
    {
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"SUSPECTS  {result.ResolvedCount} of {result.Frames.Count} frames resolved into this project");
        builder.AppendLine();

        if (result.ResolvedCount == 0)
        {
            builder.AppendLine("  Nothing in this trace resolved to a file inside the project.");
            if (result.Project.IndexedFileCount == 0)
            {
                builder.AppendLine("  The project index is empty -- check the --project path.");
            }

            builder.AppendLine();
            return;
        }

        var windows = new Dictionary<int, CodeWindow>();
        foreach (var window in result.Windows)
        {
            windows[window.FrameOrdinal] = window;
        }

        foreach (var frame in result.Frames)
        {
            if (!frame.Resolved)
            {
                continue;
            }

            builder.AppendLine(CultureInfo.InvariantCulture, $"> {frame.Symbol}");
            builder.AppendLine(CultureInfo.InvariantCulture, $"  {frame.ResolvedPath}:{frame.Line ?? 0}");

            if (windows.TryGetValue(frame.Ordinal, out var window))
            {
                WriteWindow(builder, window);
            }

            builder.AppendLine();
        }
    }

    private static void WriteWindow(StringBuilder builder, CodeWindow window)
    {
        if (window.BeyondEof)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"  (line {window.FocusLine} is past the end of the file -- it has {window.EndLine} lines; showing the tail)");
        }

        foreach (var line in window.Lines)
        {
            var marker = line.Number == window.FocusLine ? ">> " : "   ";
            builder.AppendLine(CultureInfo.InvariantCulture, $"  {marker}{line.Number,5} | {line.Text}");
        }
    }

    private static void WriteUnresolved(StringBuilder builder, AnalysisResult result)
    {
        var counts = new Dictionary<UnresolvedReason, int>();
        var namespaces = new Dictionary<UnresolvedReason, Dictionary<string, int>>();
        var total = 0;

        foreach (var frame in result.Frames)
        {
            if (frame.Resolved || frame.UnresolvedReason is null)
            {
                continue;
            }

            var reason = frame.UnresolvedReason.Value;
            counts[reason] = counts.GetValueOrDefault(reason) + 1;
            total++;

            if (!namespaces.TryGetValue(reason, out var byNamespace))
            {
                byNamespace = new Dictionary<string, int>(StringComparer.Ordinal);
                namespaces[reason] = byNamespace;
            }

            var label = NamespaceOf(frame.RawSymbol);
            byNamespace[label] = byNamespace.GetValueOrDefault(label) + 1;
        }

        if (total == 0)
        {
            return;
        }

        builder.AppendLine(CultureInfo.InvariantCulture, $"UNRESOLVED  {total} frames");

        // Sorted by count then name so output is deterministic (FR-026).
        var ordered = counts.Keys.ToList();
        ordered.Sort((a, b) => counts[b] != counts[a]
            ? counts[b].CompareTo(counts[a])
            : string.CompareOrdinal(a.ToString(), b.ToString()));

        foreach (var reason in ordered)
        {
            var examples = TopNamespaces(namespaces[reason], 3);
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"  {counts[reason],4}  {ReasonLabel(reason),-16} {examples}");
        }

        // The accounting guarantee, stated in the output so it can be checked by eye
        // as well as by test.
        var unaccounted = result.Frames.Count - total - result.ResolvedCount;
        if (unaccounted != 0)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"  WARNING: {unaccounted} frames unaccounted for");
        }

        builder.AppendLine();
    }

    private static void WriteNotices(StringBuilder builder, AnalysisResult result)
    {
        if (result.Notices.Count == 0)
        {
            return;
        }

        builder.AppendLine("LIMITS APPLIED");
        foreach (var notice in result.Notices)
        {
            builder.Append("  ").AppendLine(notice.Detail);
        }

        builder.AppendLine();
    }

    /// <summary>
    /// Reports what was withheld. Printed even when nothing was masked, so "nothing
    /// was withheld" is something the developer is told rather than has to assume.
    /// </summary>
    private static void WriteRedaction(StringBuilder builder, RedactionReport report)
    {
        if (report.Count == 0)
        {
            builder.AppendLine("REDACTED  nothing");
            return;
        }

        var parts = new List<string>();
        foreach (var (kind, n) in report.ByKind)
        {
            parts.Add($"{kind} x{n}");
        }

        parts.Sort(StringComparer.Ordinal);
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"REDACTED  {report.Count} value(s)  ({string.Join(", ", parts)})");
    }

    private static string NamespaceOf(string symbol)
    {
        foreach (var prefix in FrameworkPrefixes)
        {
            if (symbol.StartsWith(prefix, StringComparison.Ordinal))
            {
                return prefix.TrimEnd('.') + ".*";
            }
        }

        var parts = symbol.Split('.');
        if (parts.Length >= 2)
        {
            return $"{parts[0]}.{parts[1]}.*";
        }

        return parts.Length == 1 && parts[0].Length > 0 ? parts[0] : "(unknown)";
    }

    private static string TopNamespaces(Dictionary<string, int> counts, int limit)
    {
        var names = counts.Keys.ToList();
        names.Sort((a, b) => counts[b] != counts[a]
            ? counts[b].CompareTo(counts[a])
            : string.CompareOrdinal(a, b));

        if (names.Count > limit)
        {
            names = names[..limit];
        }

        return string.Join(", ", names);
    }

    private static string ReasonLabel(UnresolvedReason reason) => reason switch
    {
        UnresolvedReason.NoFileInfo => "no file info",
        UnresolvedReason.Ambiguous => "ambiguous",
        UnresolvedReason.NotInProject => "not in project",
        UnresolvedReason.FileUnreadable => "file unreadable",
        _ => reason.ToString(),
    };
}
