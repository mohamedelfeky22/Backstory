using System.Text.RegularExpressions;
using Backstory.Domain;

namespace Backstory.Parsing.Capture;

/// <summary>Decides what sort of output was captured (FR-004).</summary>
/// <remarks>
/// Classification only selects which parser runs. Getting it wrong costs accuracy,
/// never correctness: the generic fallback resolves whatever file references it
/// finds regardless.
/// </remarks>
internal static partial class Classifier
{
    private static readonly string[] TestSignals =
    [
        "failed!", "passed!", "test run failed", "tests failed",
        "assert.", "xunit", "nunit", "mstest",
        "failures:", "expected:", "but was:",
    ];

    private static readonly string[] BuildSignals =
    [
        "build failed", "compilation failed", "msbuild",
        "error cs", "error msb",
    ];

    /// <summary>"Namespace.Type: message" at the start of a line.</summary>
    /// <remarks>
    /// The optional parenthesised group before the colon carries an error code:
    /// "Npgsql.NpgsqlException (0x80004005):" and "SocketException (111):" are both
    /// ordinary output. Without it a real CI failure fell through to generic, whose
    /// extractor cannot read the "in &lt;path&gt;:line N" tail, so the trace resolved
    /// nothing at all.
    /// </remarks>
    [GeneratedRegex(@"^\s*(?:[\w.]+\.)+\w*(?:Exception|Error)\b(?:\s*\([^)]*\))?\s*:", RegexOptions.Multiline)]
    private static partial Regex ExceptionHeader();

    /// <summary>An indented frame-shaped line.</summary>
    [GeneratedRegex(@"^\s+\w+\s+\S+.*$", RegexOptions.Multiline)]
    private static partial Regex ExceptionFrame();

    /// <summary>MSBuild and Roslyn diagnostics: "File.cs(12,5): error CS1002: ...".</summary>
    [GeneratedRegex(@"^.*\(\d+,\d+\):\s*(?:error|warning)\s+\w+\d+\s*:", RegexOptions.Multiline)]
    private static partial Regex BuildDiagnostic();

    /// <summary>The header CPython prints above every traceback.</summary>
    /// <remarks>
    /// Checked before the exception heuristics because a Python traceback satisfies
    /// both of them by accident. A dotted exception name such as
    /// py_compile.PyCompileError is indistinguishable from System.NullReferenceException
    /// to <see cref="ExceptionHeader"/>, and 'File "src/bad.py", line 1' is
    /// indistinguishable from a frame to <see cref="ExceptionFrame"/>. A real captured
    /// traceback was routed to the .NET parser and yielded one useless frame instead of
    /// three good ones.
    /// <para>
    /// This is a classification heuristic, not an adapter. Dispatch remains a plain
    /// switch over two concrete parsers (FR-018, Principle IX); this only stops output
    /// the .NET parser cannot read from being handed to it.
    /// </para>
    /// </remarks>
    [GeneratedRegex(@"^\s*Traceback \(most recent call last\):", RegexOptions.Multiline)]
    private static partial Regex PythonTraceback();

    /// <summary>
    /// Order matters: an exception thrown during a test run is still an exception,
    /// and resolving its frames is more useful than knowing a test failed. So the
    /// exception check comes first and the vocabulary checks only run when no stack
    /// structure was found.
    /// </summary>
    internal static CaptureKind Classify(string cleaned)
    {
        // Exception means specifically "reference-language output the .NET parser can
        // read in full". Anything else belongs to the generic fallback, which handles
        // it well.
        if (PythonTraceback().IsMatch(cleaned))
        {
            return CaptureKind.Generic;
        }

        if (ExceptionHeader().IsMatch(cleaned) && ExceptionFrame().IsMatch(cleaned))
        {
            return CaptureKind.Exception;
        }

        if (BuildDiagnostic().IsMatch(cleaned))
        {
            return CaptureKind.Build;
        }

        var lower = cleaned.ToLowerInvariant();

        if (ContainsAny(lower, TestSignals))
        {
            return CaptureKind.Test;
        }

        return ContainsAny(lower, BuildSignals) ? CaptureKind.Build : CaptureKind.Generic;
    }

    private static bool ContainsAny(string haystack, string[] needles)
    {
        foreach (var needle in needles)
        {
            if (haystack.Contains(needle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
