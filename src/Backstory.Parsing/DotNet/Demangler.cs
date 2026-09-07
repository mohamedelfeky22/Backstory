using System.Text.RegularExpressions;

namespace Backstory.Parsing.DotNet;

/// <summary>Rewrites compiler-generated symbols into what the developer wrote.</summary>
/// <remarks>
/// Without this, generated frames read as MoveNext() or b__0(), which tells a
/// developer nothing and would carry straight into the Week 2 brief.
/// <para>
/// Demangling affects the displayed symbol only. The compiler still emits the
/// original file and line for these frames, so a miss costs readability and never
/// correctness - the right way round for a guess to fail.
/// </para>
/// </remarks>
internal static partial class Demangler
{
    /// <summary>&lt;&gt;c and &lt;&gt;c__DisplayClass4_0 - the holder a closure lives in.</summary>
    [GeneratedRegex(@"^<>c(?:__DisplayClass[\w]*)?$")]
    private static partial Regex ClosureHolder();

    /// <summary>&lt;WithLambda&gt;b__0 - a lambda declared inside WithLambda.</summary>
    [GeneratedRegex(@"^<(\w+)>b__[\w]+$")]
    private static partial Regex Lambda();

    /// <summary>&lt;WithLocal&gt;g__inner|3_0 - the local function inner inside WithLocal.</summary>
    [GeneratedRegex(@"^<(\w+)>g__(\w+)\|[\w]+$")]
    private static partial Regex LocalFunction();

    /// <summary>&lt;ProcessAsync&gt;d__12 - an async or iterator state machine.</summary>
    [GeneratedRegex(@"^<(\w+)>d__\d+$")]
    private static partial Regex StateMachine();

    /// <summary>&lt;&gt;f__AnonymousType0 - an anonymous type.</summary>
    [GeneratedRegex(@"^<>f__AnonymousType\w*$")]
    private static partial Regex AnonymousType();

    /// <summary>
    /// Returns the readable symbol and a short note naming the construct, or an
    /// empty note when the symbol was already plain.
    /// </summary>
    internal static (string Symbol, string Note) Demangle(string symbol)
    {
        if (symbol.AsSpan().IndexOfAny('<', '>', '|') < 0)
        {
            return (symbol, string.Empty);
        }

        var segments = symbol.Split('.');
        var output = new List<string>(segments.Length);
        var note = string.Empty;

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];

            if (ClosureHolder().IsMatch(segment) || AnonymousType().IsMatch(segment))
            {
                // The holder adds nothing; the segment that follows carries the name.
                continue;
            }

            var lambda = Lambda().Match(segment);
            if (lambda.Success)
            {
                output.Add(lambda.Groups[1].Value);
                note = "lambda";
                continue;
            }

            var local = LocalFunction().Match(segment);
            if (local.Success)
            {
                output.Add(local.Groups[1].Value);
                output.Add(local.Groups[2].Value);
                note = "local function";
                continue;
            }

            var machine = StateMachine().Match(segment);
            if (machine.Success)
            {
                output.Add(machine.Groups[1].Value);
                note = "async";

                // MoveNext is machinery, not the developer's method.
                if (i + 1 < segments.Length && segments[i + 1] == "MoveNext")
                {
                    i++;
                }

                continue;
            }

            output.Add(segment);
        }

        return output.Count == 0 ? (symbol, string.Empty) : (string.Join('.', output), note);
    }
}
