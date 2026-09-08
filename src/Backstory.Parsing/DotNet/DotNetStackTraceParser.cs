using System.Text.RegularExpressions;
using Backstory.Domain;

namespace Backstory.Parsing.DotNet;

/// <summary>
/// Parses .NET exception output into an error chain and ordered frames
/// (FR-005, FR-006, FR-007, FR-008).
/// </summary>
/// <remarks>
/// Pure: text in, domain out. It resolves nothing and opens nothing - mapping a file
/// reference onto a real path is the resolver's job, and keeping that separation is
/// what lets this run against a corpus with no filesystem.
/// </remarks>
public static partial class DotNetStackTraceParser
{
    /// <summary>
    /// An exception header: a dotted type, a colon, a message. The optional "---&gt;"
    /// prefix introduces an inner exception.
    /// </summary>
    /// <remarks>
    /// The optional parenthesised group before the colon carries an error code, which
    /// several widely-used libraries emit: "Npgsql.NpgsqlException (0x80004005):" and
    /// "System.Net.Sockets.SocketException (111):". Without it the header did not match
    /// at all, so a real CI failure was classified as generic output and resolved
    /// nothing.
    /// </remarks>
    [GeneratedRegex(@"^\s*(?:--->\s*)?((?:[A-Za-z_]\w*\.)+[A-Za-z_]\w*(?:\+\w+)?)(?:\s*\([^)]*\))?\s*:\s*(.*)$")]
    private static partial Regex Header();

    /// <summary>
    /// Reads captured output. Frames are returned in the order they appeared,
    /// including the inner exception's frames, because the deepest frame is the one
    /// that threw and it appears first.
    /// </summary>
    public static ParseOutcome Parse(string cleaned)
    {
        var frames = new List<Frame>();
        var chain = new List<CapturedError>();
        var truncated = false;
        var ordinal = 0;

        foreach (var line in cleaned.Split('\n'))
        {
            if (IsSeparator(line))
            {
                continue;
            }

            if (FrameLineParser.TryParse(line, out var parsed))
            {
                if (frames.Count >= Limits.FrameCount)
                {
                    truncated = true;
                    continue;
                }

                frames.Add(BuildFrame(ordinal, line, parsed));
                ordinal++;
                continue;
            }

            var header = Header().Match(line);
            if (header.Success)
            {
                chain.Add(new CapturedError
                {
                    Type = header.Groups[1].Value,
                    Message = header.Groups[2].Value.Trim(),
                });
            }
        }

        return new ParseOutcome(LinkChain(chain), frames, truncated);
    }

    /// <summary>
    /// Turns a parsed line into a domain frame. Every frame leaves here unresolved:
    /// resolution is a separate stage with a separate input, and conflating them
    /// would make the parser untestable without a filesystem.
    /// </summary>
    private static Frame BuildFrame(int ordinal, string raw, FrameLine parsed)
    {
        var (symbol, note) = Demangler.Demangle(parsed.Symbol);
        if (note.Length > 0)
        {
            symbol = $"{symbol} ({note})";
        }

        return new Frame
        {
            Ordinal = ordinal,
            Raw = raw.TrimEnd(' ', '\t'),
            Symbol = symbol,
            RawSymbol = parsed.Symbol,
            FileRef = parsed.File,
            Line = parsed.File is null ? null : parsed.Line,
        }.AsUnresolved(UnresolvedReason.NoFileInfo);
    }

    /// <summary>
    /// Wires headers into an inner-exception chain. .NET prints the outermost
    /// exception first and each inner one after a "---&gt;", so the order
    /// encountered is outer to inner.
    /// </summary>
    private static CapturedError? LinkChain(List<CapturedError> chain)
    {
        if (chain.Count == 0)
        {
            return null;
        }

        if (chain.Count > Limits.MaxErrorChainDepth)
        {
            chain = chain[..Limits.MaxErrorChainDepth];
        }

        var current = chain[^1];
        for (var i = chain.Count - 2; i >= 0; i--)
        {
            current = chain[i] with { Inner = current };
        }

        return current;
    }

    /// <summary>
    /// Whether a line is one of the runtime's segment markers. Matched structurally
    /// on the leading dashes rather than on the English text, which is localised.
    /// </summary>
    private static bool IsSeparator(string line)
    {
        var trimmed = line.Trim();
        return trimmed.StartsWith("---", StringComparison.Ordinal)
            && !trimmed.StartsWith("--->", StringComparison.Ordinal);
    }
}
