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
        if (reference.Frames.Count > 0)
        {
            return reference;
        }

        // A test or build failure from another ecosystem - pytest, jest, a linter.
        // Keep whatever error header was recognised and let the fallback find the
        // locations.
        return new ParseOutcome(reference.Error, PathLineExtractor.Extract(captured.Cleaned), false);
    }
}
