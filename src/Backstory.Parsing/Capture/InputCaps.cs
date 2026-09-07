using System.Text;
using Backstory.Domain;

namespace Backstory.Parsing.Capture;

/// <summary>Bounds captured text by total size and per-line length (FR-027).</summary>
/// <remarks>
/// A security control, not a performance tweak: Principle VIII requires that no
/// single crafted line can dominate the output, because the text may have been
/// written by someone other than the developer.
/// <para>
/// These live here rather than at the entrypoint so every caller inherits them. The
/// CLI reads the bytes; this applies the bounds. Nothing is truncated silently -
/// each cap that fires produces a notice that travels to the renderer.
/// </para>
/// </remarks>
internal static class InputCaps
{
    internal static (string Text, List<CapNotice> Notices) Apply(string raw)
    {
        var notices = new List<CapNotice>();
        var text = raw;

        if (text.Length > Limits.TotalInputBytes)
        {
            text = text[..Limits.TotalInputBytes];
            notices.Add(new CapNotice
            {
                Cap = CapKind.TotalInput,
                Limit = Limits.TotalInputBytes,
                Detail = $"input truncated to {Limits.TotalInputBytes / (1024 * 1024)} MB; the remainder was not analysed",
            });
        }

        var (capped, truncatedLines) = CapLines(text);
        if (truncatedLines > 0)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.LineLength,
                Limit = Limits.LineLengthBytes,
                Detail = $"{truncatedLines} line(s) longer than {Limits.LineLengthBytes / 1024} KB were truncated",
            });
        }

        return (capped, notices);
    }

    /// <summary>
    /// Truncates over-long lines, keeping a visible marker so a reader can tell a
    /// line that was cut from one that genuinely ended there (Principle VII).
    /// </summary>
    private static (string Text, int Truncated) CapLines(string text)
    {
        if (!HasOverlongLine(text))
        {
            return (text, 0);
        }

        var builder = new StringBuilder(text.Length);
        var truncated = 0;
        var first = true;

        foreach (var line in text.Split('\n'))
        {
            if (!first)
            {
                builder.Append('\n');
            }

            first = false;

            if (line.Length <= Limits.LineLengthBytes)
            {
                builder.Append(line);
                continue;
            }

            builder.Append(line, 0, Limits.LineLengthBytes).Append(" ...[line truncated]");
            truncated++;
        }

        return (builder.ToString(), truncated);
    }

    /// <summary>
    /// Avoids splitting and rejoining in the common case where no line is anywhere
    /// near the limit.
    /// </summary>
    private static bool HasOverlongLine(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n')
            {
                continue;
            }

            if (i - start > Limits.LineLengthBytes)
            {
                return true;
            }

            start = i + 1;
        }

        return text.Length - start > Limits.LineLengthBytes;
    }
}
