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
        if (!symbol.Contains('.', StringComparison.Ordinal))
        {
            // A dotted symbol is what separates a frame from prose that happens to
            // contain a bracket.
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
}
