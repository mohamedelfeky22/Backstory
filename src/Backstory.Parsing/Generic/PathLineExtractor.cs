using System.Globalization;
using System.Linq;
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
    /// <remarks>
    /// Brackets are excluded from the path itself. They used to be allowed, which was
    /// invisible until a Java frame arrived: in
    /// "at com.example.auth.AuthManager.validateUser(AuthManager.java:65)" the path
    /// ran backwards through the opening bracket and captured
    /// "com.example.auth.AuthManager.validateUser(AuthManager.java", which matches
    /// nothing. Excluding brackets stops the path at "AuthManager.java", which is all
    /// a JVM trace gives and all the index needs.
    /// </remarks>
    [GeneratedRegex("""((?:[A-Za-z]:[\\/])?[^\s:*?"<>|,;()]+\.[A-Za-z][A-Za-z0-9]{0,4})[:(]\s*(\d+)""")]
    private static partial Regex PathLine();

    /// <summary>
    /// Finds the quoted form Python uses: File "path", line 12.
    /// </summary>
    /// <remarks>
    /// A second shape, not a second parser. The path is quoted and the line number
    /// follows a keyword rather than a colon, so <see cref="PathLine"/> cannot see it
    /// -- a real Python traceback resolved nothing at all before this existed, which
    /// is a poor showing for the language most likely to be pasted after C#.
    /// <para>
    /// The keywords are matched literally because Python does not localise
    /// tracebacks. Adding a shape to the concrete fallback is not an adapter: there
    /// is still no interface, no registry and no plugin table (FR-018, Principle IX).
    /// Shapes are added only when a real sample proves one is missing.
    /// </para>
    /// </remarks>
    [GeneratedRegex("""File\s+"([^"]+)",\s*line\s+(\d+)""")]
    private static partial Regex QuotedFileLine();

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
            // The quoted form is tried first: a Python traceback line also contains a
            // bare "path.py", and matching that instead would capture the wrong span.
            var matches = QuotedFileLine().Matches(line).Concat(PathLine().Matches(line));

            foreach (var match in matches)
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
