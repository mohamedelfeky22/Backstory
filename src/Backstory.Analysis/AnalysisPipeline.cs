using Backstory.Domain;
using Backstory.Parsing;
using Backstory.Parsing.Capture;
using Backstory.Parsing.DotNet;
using Backstory.Parsing.Generic;
using Backstory.Resolution;

namespace Backstory.Analysis;

/// <summary>Composes the pipeline stages into a single analysis.</summary>
/// <remarks>
/// detect -&gt; capture -&gt; classify -&gt; parse -&gt; resolve -&gt; read -&gt; redact.
/// <para>
/// Composition only: no business rules of its own. Each stage is a pure function of
/// its input plus the immutable project and index, which is what makes output
/// byte-identical across runs (FR-026).
/// </para>
/// </remarks>
public static class AnalysisPipeline
{
    /// <summary>Runs the analysis.</summary>
    /// <exception cref="ProjectRootException">The project root cannot be used.</exception>
    public static AnalysisResult Run(AnalysisOptions options)
    {
        var project = ProjectDetector.Detect(options.ProjectRoot);
        var index = FileIndex.Create(project.Root);
        project = project with { IndexedFileCount = index.FileCount };

        var captured = Capturer.Capture(options.Input);
        var redactor = new Redactor();

        var parsed = ParseCaptured(captured);

        var frames = FrameResolver.Resolve(index, parsed.Frames);

        // Frame.Raw is verbatim captured text and is echoed in the JSON document, so
        // it is a display path like any other and must be masked (FR-022).
        frames = MaskFrameText(redactor, frames);

        var (windows, demoted, sourceNotices) = ReadWindows(redactor, frames, options.Context);
        frames = demoted;

        var notices = new List<CapNotice>(captured.CapsApplied);
        notices.AddRange(sourceNotices);
        if (parsed.Truncated)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.FrameCount,
                Limit = Limits.FrameCount,
                Detail = $"only the first {Limits.FrameCount} frames were parsed",
            });
        }

        return new AnalysisResult
        {
            Project = project,
            Kind = captured.Kind,
            Error = MaskError(redactor, parsed.Error),
            Frames = frames,
            Windows = windows,
            Notices = notices,
            ResolvedCount = CountResolved(frames),
            Redaction = redactor.Report(),
        };
    }

    /// <summary>Dispatches to a parser based on what the output looks like.</summary>
    /// <remarks>
    /// A plain switch calling a concrete method. There is deliberately no parser
    /// interface, no registry and no plugin table: FR-018 and Principle IX forbid
    /// designing that abstraction before a second reference language exists to shape
    /// it. When one is added, that is when the contract gets designed.
    /// </remarks>
    private static ParseOutcome ParseCaptured(CapturedOutput captured) => captured.Kind switch
    {
        CaptureKind.Exception => DotNetStackTraceParser.Parse(captured.Cleaned),

        // Build output, test output and anything unrecognised go through the
        // path:line fallback, which handles a surprising share of them.
        _ => new ParseOutcome(null, PathLineExtractor.Extract(captured.Cleaned), false),
    };

    private static IReadOnlyList<Frame> MaskFrameText(Redactor redactor, IReadOnlyList<Frame> frames)
    {
        var masked = new List<Frame>(frames.Count);

        foreach (var frame in frames)
        {
            masked.Add(frame with { Raw = redactor.Text(frame.Raw) });
        }

        return masked;
    }

    /// <summary>Reads source around each resolved user-code frame.</summary>
    /// <remarks>
    /// Windows are read only for user code: framework frames are code the developer
    /// did not write and cannot change, so showing their source would be noise.
    /// <para>
    /// A frame whose file cannot be read is demoted back to unresolved with
    /// file_unreadable rather than left claiming a path that produced nothing. That
    /// keeps the frame invariant true and the accounting honest.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<CodeWindow> Windows, IReadOnlyList<Frame> Frames, List<CapNotice> Notices) ReadWindows(
        Redactor redactor, IReadOnlyList<Frame> frames, int context)
    {
        var windows = new List<CodeWindow>();
        var updated = new List<Frame>(frames.Count);
        var notices = new List<CapNotice>();
        var oversize = 0;
        var capped = 0;

        foreach (var frame in frames)
        {
            if (!frame.Resolved || frame.Line is null)
            {
                updated.Add(frame);
                continue;
            }

            if (windows.Count >= Limits.WindowCount)
            {
                // Skipped by the window cap specifically, which is a different fact
                // from a file being too large to render.
                capped++;
                updated.Add(frame);
                continue;
            }

            var (window, outcome) = SourceReader.TryRead(frame.ResolvedPath!, frame.Line.Value, context);

            switch (outcome)
            {
                case SourceReadOutcome.TooLarge:
                    // The path and line are still true and still useful, so the frame
                    // stays resolved. Only the source window is withheld, and FR-027
                    // requires saying so rather than leaving a silent hole.
                    oversize++;
                    updated.Add(frame);
                    continue;

                case SourceReadOutcome.Unreadable:
                    updated.Add(frame.AsUnresolved(UnresolvedReason.FileUnreadable));
                    continue;
            }

            windows.Add(window! with
            {
                FrameOrdinal = frame.Ordinal,
                Lines = redactor.Lines(window!.Lines),
            });

            updated.Add(frame);
        }

        if (capped > 0)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.WindowCount,
                Limit = Limits.WindowCount,
                Detail = $"source shown for the first {windows.Count} frames; {capped} further resolved frame(s) were not rendered",
            });
        }

        if (oversize > 0)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.FileSize,
                Limit = Limits.FileSizeBytes,
                Detail = $"source withheld for {oversize} frame(s) in files larger than {Limits.FileSizeBytes / (1024 * 1024)} MB",
            });
        }

        return (windows, updated, notices);
    }

    /// <summary>Masks an error chain, respecting the depth cap.</summary>
    private static CapturedError? MaskError(Redactor redactor, CapturedError? error)
    {
        if (error is null)
        {
            return null;
        }

        var inner = MaskError(redactor, error.Inner);
        return error with { Message = redactor.Text(error.Message), Inner = inner };
    }

    private static int CountResolved(IReadOnlyList<Frame> frames)
    {
        var n = 0;
        foreach (var frame in frames)
        {
            if (frame.Resolved)
            {
                n++;
            }
        }

        return n;
    }
}
