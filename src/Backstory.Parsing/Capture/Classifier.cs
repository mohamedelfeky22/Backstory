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
    [GeneratedRegex(@"^\s*(?:[\w.]+\.)+\w*(?:Exception|Error)\b\s*:", RegexOptions.Multiline)]
    private static partial Regex ExceptionHeader();

    /// <summary>An indented frame-shaped line.</summary>
    [GeneratedRegex(@"^\s+\w+\s+\S+.*$", RegexOptions.Multiline)]
    private static partial Regex ExceptionFrame();

    /// <summary>MSBuild and Roslyn diagnostics: "File.cs(12,5): error CS1002: ...".</summary>
    [GeneratedRegex(@"^.*\(\d+,\d+\):\s*(?:error|warning)\s+\w+\d+\s*:", RegexOptions.Multiline)]
    private static partial Regex BuildDiagnostic();

    /// <summary>
    /// Order matters: an exception thrown during a test run is still an exception,
    /// and resolving its frames is more useful than knowing a test failed. So the
    /// exception check comes first and the vocabulary checks only run when no stack
    /// structure was found.
    /// </summary>
    internal static CaptureKind Classify(string cleaned)
    {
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
