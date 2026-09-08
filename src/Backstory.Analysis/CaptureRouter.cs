using Backstory.Domain;
using Backstory.Parsing;
using Backstory.Parsing.DotNet;
using Backstory.Parsing.Generic;

namespace Backstory.Analysis;

/// <summary>
/// Decides which parser reads a block of captured output, and runs it.
/// </summary>
/// <remarks>
/// Public, and deliberately so. The corpus previously carried its own copy of this
/// decision, which meant the samples could agree with themselves while disagreeing
/// with the product: a routing defect fixed in the pipeline left the corpus passing
/// on the old behaviour, and a real xUnit trace that resolved fine through the CLI
/// resolved nothing through the harness. A test that reimplements the thing it is
/// testing is not a test of it. One implementation, exercised by both.
/// <para>
/// Still a plain branch over two concrete parsers. There is no parser interface, no
/// registry and no plugin table, because FR-018 and Principle IX forbid designing
/// that abstraction before a second reference language exists to shape it.
/// </para>
/// </remarks>
public static class CaptureRouter
{
    /// <summary>Parses captured output with whichever parser can read it.</summary>
    public static ParseOutcome Parse(CapturedOutput captured)
    {
        if (captured.Kind is CaptureKind.Generic)
        {
            return new ParseOutcome(null, PathLineExtractor.Extract(captured.Cleaned), false);
        }

        // Exception, test and build output can all carry reference-language frames: a
        // failing xUnit test prints the same "in <path>:line N" tail an exception does.
        // Routing on the classification alone sent that to the generic extractor, which
        // cannot read the tail at all, so a real test failure resolved zero frames
        // rather than merely fewer. The classifier's promise that a misread costs
        // accuracy and never correctness only holds if every kind that might carry
        // those frames is offered to the parser that understands them.
        var reference = DotNetStackTraceParser.Parse(captured.Cleaned);
        if (reference.Frames.Any(f => f.FileRef is not null))
        {
            return reference;
        }

        // The reference parser found no locations, so try the fallback.
        //
        // Frames alone are not enough to prefer the reference parse. A Java trace
        // classifies as an exception - "java.lang.NullPointerException:" is
        // indistinguishable from a .NET type name - and its frames parse cleanly right
        // up to the location, which sits inside the brackets as "(AuthManager.java:65)"
        // rather than after them. The reference parser then returns four frames that
        // can never resolve, and preferring it on frame count alone would have thrown
        // away the only reading that works.
        var fallback = PathLineExtractor.Extract(captured.Cleaned);
        if (fallback.Count > 0)
        {
            return new ParseOutcome(reference.Error, fallback, false);
        }

        // Neither found a location. Keep the reference frames: a release build without
        // debug symbols legitimately has frames and no locations at all, and reporting
        // them as no_file_info is more useful than reporting nothing.
        return reference;
    }
}
