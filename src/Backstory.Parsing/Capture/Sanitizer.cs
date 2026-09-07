using System.Text;

namespace Backstory.Parsing.Capture;

/// <summary>Strips ANSI escape sequences and control characters (FR-009).</summary>
/// <remarks>
/// Two reasons this matters. Practically, output pasted from a container or a CI log
/// is full of colour codes that would defeat frame parsing. Constitutionally,
/// Principle VIII requires control noise stripped before captured text is
/// serialised, because escape sequences are a way to make text render as something
/// other than what it is.
/// </remarks>
internal static class Sanitizer
{
    internal static string Clean(string text)
    {
        if (!NeedsCleaning(text))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length);

        for (var i = 0; i < text.Length;)
        {
            var escapeLength = AnsiSequenceLength(text, i);
            if (escapeLength > 0)
            {
                i += escapeLength;
                continue;
            }

            var c = text[i];
            switch (c)
            {
                case '\n':
                case '\t':
                    builder.Append(c);
                    break;

                case '\r':
                    // Normalise CRLF to LF so line handling is uniform across the
                    // Windows and POSIX traces this tool accepts side by side.
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                        continue;
                    }

                    builder.Append('\n');
                    break;

                default:
                    // Bells, backspaces and the rest carry no information and can
                    // misrepresent what the text says.
                    if (!char.IsControl(c))
                    {
                        builder.Append(c);
                    }

                    break;
            }

            i++;
        }

        return builder.ToString();
    }

    private static bool NeedsCleaning(string text)
    {
        foreach (var c in text)
        {
            if (c is '\n' or '\t')
            {
                continue;
            }

            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the length of an ANSI escape sequence at <paramref name="start"/>, or
    /// zero if there is not one. Handles CSI and OSC, which cover the colouring and
    /// title-setting real terminal output contains.
    /// </summary>
    private static int AnsiSequenceLength(string text, int start)
    {
        if (start + 1 >= text.Length || text[start] != '\u001b')
        {
            return 0;
        }

        switch (text[start + 1])
        {
            case '[':
                for (var i = start + 2; i < text.Length; i++)
                {
                    if (text[i] >= '\u0040' && text[i] <= '\u007e')
                    {
                        return i - start + 1;
                    }
                }

                return text.Length - start;

            case ']':
                for (var i = start + 2; i < text.Length; i++)
                {
                    if (text[i] == '\u0007')
                    {
                        return i - start + 1;
                    }

                    if (text[i] == '\u001b' && i + 1 < text.Length && text[i + 1] == '\\')
                    {
                        return i - start + 2;
                    }
                }

                return text.Length - start;

            default:
                return 2;
        }
    }
}
