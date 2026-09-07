using System.Globalization;
using System.Text.RegularExpressions;
using Backstory.Domain;

namespace Backstory.Parsing.Generic;

/// <summary>
/// Pulls file references out of output that has no dedicated parser (FR-017).
/// </summary>
/// <remarks>
/// Deliberately shares no type or interface with the .NET parser. Dispatch is a
/// plain switch in the analysis layer; there is no registry and no plugin table,
/// because FR-018 and Principle IX forbid designing the abstraction before a second
/// reference language exists to test it against.
/// </remarks>
public static partial class PathLineExtractor
{
    /// <summary>
    /// Finds "path:line" and "path(line" references in arbitrary text. One pattern
    /// covers a surprising share of build errors, linter output and test failures
    /// across ecosystems, which is why the fallback earns its place for so little
    /// code. An optional drive prefix is allowed so Windows absolute paths survive;
    /// the colon inside "C:\" would otherwise terminate the path.
    /// </summary>
    [GeneratedRegex("""((?:[A-Za-z]:[\\/])?[^\s:*?"<>|,;]+\.[A-Za-z][A-Za-z0-9]{0,4})[:(]\s*(\d+)""")]
    private static partial Regex PathLine();

    /// <summary>
    /// Extracts references. Duplicates are collapsed: build output repeats the same
    /// location on many lines, and twenty identical frames would bury the answer
    /// rather than reveal it.
    /// </summary>
    public static IReadOnlyList<Frame> Extract(string cleaned)
    {
        var frames = new List<Frame>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordinal = 0;

        foreach (var line in cleaned.Split('\n'))
        {
            foreach (Match match in PathLine().Matches(line))
            {
                if (frames.Count >= Limits.FrameCount)
                {
                    return frames;
                }

                var path = match.Groups[1].Value;
                if (!int.TryParse(match.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    continue;
                }

                if (!seen.Add($"{path}:{number}"))
                {
                    continue;
                }

                frames.Add(new Frame
                {
                    Ordinal = ordinal,
                    Raw = line.Trim(),
                    Symbol = PathBase(path),
                    RawSymbol = PathBase(path),
                    FileRef = path,
                    Line = number,
                }.AsUnresolved(UnresolvedReason.NotInProject));

                ordinal++;
            }
        }

        return frames;
    }

    /// <summary>
    /// The filename, used as a stand-in symbol since generic output carries no
    /// function name.
    /// </summary>
    private static string PathBase(string path)
    {
        var index = path.AsSpan().LastIndexOfAny('/', '\\');
        return index >= 0 ? path[(index + 1)..] : path;
    }
}
