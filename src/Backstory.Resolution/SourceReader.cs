using System.Text;
using Backstory.Domain;

namespace Backstory.Resolution;

/// <summary>Reads windows of source around resolved frames.</summary>
/// <remarks>
/// The file is only ever read. Principle VI forbids writing to a developer's source,
/// and SC-006 verifies by checksum that nothing changed.
/// <para>
/// Reading is deliberately forgiving. A file with an unexpected encoding, or a line
/// number past the end because the file was edited after the crash, still produces a
/// usable window - the developer needs to see their code at the moment they most
/// need to see it, and an error message instead of source is the least useful thing
/// this could do.
/// </para>
/// </remarks>
public static class SourceReader
{
    /// <summary>
    /// Returns a window around <paramref name="focusLine"/>, together with why.
    /// </summary>
    /// <remarks>
    /// A null window is never the whole story. TooLarge and Unreadable are different
    /// facts and the caller reports them differently: an oversize file keeps its
    /// resolved path and raises a cap notice, while an unopenable one is demoted.
    /// </remarks>
    public static (CodeWindow? Window, SourceReadOutcome Outcome) TryRead(string path, int focusLine, int context)
    {
        if (context <= 0)
        {
            context = Limits.DefaultContext;
        }

        byte[] raw;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return (null, SourceReadOutcome.Unreadable);
            }

            if (info.Length > Limits.FileSizeBytes)
            {
                // Resolved perfectly well; simply too large to render. Saying so is
                // required by FR-027 and is the caller's job.
                return (null, SourceReadOutcome.TooLarge);
            }

            raw = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, SourceReadOutcome.Unreadable);
        }

        var (text, encoding) = Decode(raw);
        var lines = text.Split('\n');

        // A trailing newline produces a final empty element that is not a real line.
        var count = lines.Length;
        if (count > 0 && lines[count - 1].Length == 0)
        {
            count--;
        }

        return (BuildWindow(path, lines, count, focusLine, context, encoding), SourceReadOutcome.Read);
    }

    private static CodeWindow BuildWindow(
        string path, string[] lines, int total, int focusLine, int context, SourceEncoding encoding)
    {
        var beyondEof = focusLine > total || focusLine < 1;

        // Show the tail rather than nothing. The developer can still see the shape of
        // the file and work out that it moved on since the crash.
        var anchor = beyondEof ? total : focusLine;

        var start = Math.Max(1, anchor - context);
        var end = Math.Min(total, anchor + context);

        var window = new List<SourceLine>(Math.Max(0, end - start + 1));
        for (var n = start; n <= end; n++)
        {
            window.Add(new SourceLine
            {
                Number = n,
                Text = lines[n - 1].TrimEnd('\r'),
            });
        }

        return new CodeWindow
        {
            FrameOrdinal = -1,
            Path = path,
            StartLine = start,
            EndLine = end,
            FocusLine = focusLine,
            Lines = window,
            BeyondEof = beyondEof,
            Encoding = encoding,
        };
    }

    /// <summary>
    /// Turns file bytes into text, reporting which encoding was used. Byte-order
    /// marks are honoured, valid UTF-8 is used as-is, and anything else falls back to
    /// a byte-to-char mapping. The fallback is lossy for non-Latin text but never
    /// fails, which is the right trade for a viewer.
    /// </summary>
    private static (string Text, SourceEncoding Encoding) Decode(byte[] raw)
    {
        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
        {
            return (Encoding.UTF8.GetString(raw, 3, raw.Length - 3), SourceEncoding.Utf8Bom);
        }

        if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
        {
            return (Encoding.Unicode.GetString(raw, 2, raw.Length - 2), SourceEncoding.Utf16Le);
        }

        if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2), SourceEncoding.Utf16Be);
        }

        try
        {
            var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return (strict.GetString(raw), SourceEncoding.Utf8);
        }
        catch (DecoderFallbackException)
        {
            var builder = new StringBuilder(raw.Length);
            foreach (var b in raw)
            {
                builder.Append((char)b);
            }

            return (builder.ToString(), SourceEncoding.Fallback);
        }
    }
}
