using System.Globalization;
using System.Text.RegularExpressions;

namespace Backstory.Parsing.DotNet;

/// <summary>The raw text of one frame line, before demangling.</summary>
internal readonly record struct FrameLine(string Symbol, string? File, int Line);

/// <summary>Reads a single line of a stack trace as a frame.</summary>
internal static partial class FrameLineParser
{
    /// <summary>
    /// Extracts the file and line from the tail of a frame line. The shape is:
    /// <code>
    /// ...Process(Order order) in C:\build\src\OrderService.cs:line 18
    /// </code>
    /// The separator word and the "line" keyword come from framework resource
    /// strings and are translated on a localised runtime, so neither is matched
    /// literally. What anchors the match is structural: a closing parenthesis, then
    /// a path ending in a file extension, then a colon, then digits at end of line.
    /// <para>
    /// Two details are load-bearing. The path group is greedy and must end in an
    /// extension, and the keyword between the colon and the digits may not contain a
    /// path separator. An earlier lazy form matched the drive letter alone on short
    /// Windows paths: "C:uild\src\Huge.cs:line 3" let the keyword span
    /// "uild\src\Huge.cs:line " and captured a file reference of just "C". It
    /// only stayed hidden because every path under test was long enough to overflow
    /// the keyword's length bound.
    /// </para>
    /// </summary>
    [GeneratedRegex(@"\)\s+\S+\s+(.+\.[A-Za-z0-9]+):\s*[^\d/\\]{0,24}(\d+)\s*$")]
    private static partial Regex Location();

    /// <summary>
    /// Reads one line as a stack frame, reporting whether it is one.
    /// </summary>
    /// <remarks>
    /// A frame line is indented, has a leading marker word ("at", or its
    /// translation), and carries a dotted symbol followed by a parameter list. The
    /// location tail is optional: a build without debug symbols produces frames with
    /// a symbol and nothing else, and those still matter - they become no_file_info
    /// rather than disappearing.
    /// </remarks>
    internal static bool TryParse(string line, out FrameLine frame)
    {
        frame = default;

        var body = line.TrimStart(' ', '\t');
        if (body.Length == line.Length || body.Length == 0)
        {
            // Frame lines are always indented. The exception header is not.
            return false;
        }

        var space = body.AsSpan().IndexOfAny(' ', '\t');
        if (space < 0)
        {
            return false;
        }

        var rest = body[space..].TrimStart(' ', '\t');

        var open = rest.IndexOf('(', StringComparison.Ordinal);
        if (open <= 0)
        {
            return false;
        }

        var symbol = rest[..open];
        if (!IsPlausibleSymbol(symbol))
        {
            return false;
        }

        var match = Location().Match(rest);
        if (match.Success &&
            int.TryParse(match.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            frame = new FrameLine(symbol, match.Groups[1].Value.Trim(), number);
            return true;
        }

        frame = new FrameLine(symbol, null, 0);
        return true;
    }

    /// <summary>
    /// Whether the text before the parameter list looks like a method symbol rather
    /// than prose that happens to contain a bracket.
    /// </summary>
    /// <remarks>
    /// The discriminator is the absence of whitespace, not the presence of a dot.
    /// Requiring a dot silently dropped runtime-generated dispatch stubs, which carry
    /// no namespace at all: a real ASP.NET trace containing
    /// "lambda_method15(Closure, Object, Object[])" reported nine frames where the
    /// developer could count ten. Losing a frame is a small inaccuracy on its own and
    /// a serious one against Principle VII, which promises that every frame is
    /// accounted for -- a reader who cannot reconcile our count against their trace
    /// has no reason to trust the rest of the analysis.
    /// <para>
    /// Prose is still rejected: "at least 5 items (see docs)" leaves "least 5 items "
    /// before the bracket, and the whitespace gives it away. Only text classified as
    /// reference-language exception output reaches this method at all, which bounds
    /// the risk further.
    /// </para>
    /// </remarks>
    private static bool IsPlausibleSymbol(string symbol)
    {
        if (symbol.Length == 0)
        {
            return false;
        }

        // Mangled names begin with '<'; ordinary ones with a letter or underscore.
        var first = symbol[0];
        if (!char.IsLetter(first) && first != '_' && first != '<')
        {
            return false;
        }

        foreach (var c in symbol)
        {
            if (char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        return true;
    }
}
