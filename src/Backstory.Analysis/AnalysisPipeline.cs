using Backstory.Domain;
using Backstory.Git;
using Backstory.Memory;
using Backstory.Ranking;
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
        var redactor = options.DenyList.Count > 0 ? new Redactor(options.DenyList) : new Redactor();

        var parsed = CaptureRouter.Parse(captured);

        var frames = FrameResolver.Resolve(index, parsed.Frames);

        // Frame.Raw is verbatim captured text and is echoed in the JSON document, so
        // it is a display path like any other and must be masked (FR-022).
        frames = MaskFrameText(redactor, frames);

        var (windows, demoted, sourceNotices) = ReadWindows(redactor, frames, options.Context);
        frames = demoted;

        var (gitEvidence, gitNotices) = GatherGitEvidence(redactor, project.Root, frames, options);

        var signature = SignatureCalculator.Compute(parsed.Error, captured.Kind);

        // The store is opened once and held across the whole tail of the pipeline,
        // because the two things it does happen at opposite ends of it. The lookup has
        // to run before ranking - "this error was solved here before" is one of the two
        // very-high signals and cannot fire retroactively - while the record has to run
        // after, because frames, evidence and suspects are what is worth remembering
        // and none of them exist yet.
        using var store = options.IncludeMemory
            ? new CaseStore(options.StorePath ?? CaseStore.DefaultPath())
            : null;

        var available = store is { IsAvailable: true };
        var prior = available ? store!.FindPrior(project.Root, signature) : null;

        var suspects = SuspectRanker.Rank(frames, gitEvidence, new RankingContext
        {
            Now = options.Now,
            DependencyLastChangedAt = options.IncludeGit
                ? DependencyManifest.LastChangedAt(project.Root, project.BuildSystem, options.Now - options.RecencyWindow)
                : null,
            PriorOccurrence = prior,
        });

        var notices = new List<CapNotice>(captured.CapsApplied);
        notices.AddRange(sourceNotices);
        notices.AddRange(gitNotices);

        if (parsed.Truncated)
        {
            notices.Add(new CapNotice
            {
                Cap = CapKind.FrameCount,
                Limit = Limits.FrameCount,
                Detail = $"only the first {Limits.FrameCount} frames were parsed",
            });
        }

        var result = new AnalysisResult
        {
            Project = project,
            Kind = captured.Kind,
            RawInput = redactor.Text(captured.Raw),
            Error = MaskError(redactor, parsed.Error),
            Frames = frames,
            Windows = windows,
            GitEvidence = gitEvidence,
            Suspects = suspects,
            PriorOccurrence = prior,
            Signature = signature,
            MemoryUnavailable = store?.Unavailable,
            Notices = notices,
            ResolvedCount = CountResolved(frames),
            Redaction = redactor.Report(),
        };

        // Recalled above whenever the store is open; recorded only when this analysis is
        // one the developer actually performed. A brief composed for an analysis already
        // on screen reads history and writes nothing.
        return available && options.RecordCase
            ? RecordCase(store!, redactor, captured, parsed, signature, options, result)
            : result;
    }

    /// <summary>
    /// Files the finished analysis, and stamps the result with the case identifier.
    /// </summary>
    /// <remarks>
    /// Recorded last, and deliberately. A case row on its own says only that an error
    /// happened; the frames, the source windows, the Git evidence and the ranked
    /// suspects are what the analysis actually found, and they exist only once the
    /// pipeline has finished. Filing the case early and the detail never was the gap
    /// that made the store a counter rather than a memory.
    /// <para>
    /// The identifier travels back out on the result so that the delivery layer can
    /// attach the brief it composes to the same case (FR-016).
    /// </para>
    /// <para>
    /// Every failure here degrades. A developer runs this while something is already
    /// broken, and a locked database is not a reason to withhold the analysis they came
    /// for - it costs case memory and nothing else.
    /// </para>
    /// </remarks>
    private static AnalysisResult RecordCase(
        CaseStore store,
        Redactor redactor,
        CapturedOutput captured,
        ParseOutcome parsed,
        ErrorSignature signature,
        AnalysisOptions options,
        AnalysisResult result)
    {
        var caseId = store.Record(new CaseRecord
        {
            ProjectRoot = result.Project.Root,
            Signature = signature,
            Kind = captured.Kind,
            ErrorType = parsed.Error?.Type,

            // Redacted BEFORE it reaches the database. The store persists to disk and
            // outlives the run, so an unmasked secret written here would sit in a
            // developer's home directory indefinitely - a longer-lived exposure than
            // anything printed to a terminal.
            ErrorMessage = parsed.Error is null ? null : redactor.Text(parsed.Error.Message),
            RawInput = redactor.Text(captured.Raw),
            DetectedLanguage = result.Project.DetectedLanguage?.ToString(),
            BuildSystem = result.Project.BuildSystem?.ToString(),
            At = options.Now,
        });

        if (caseId is not { } id)
        {
            return result;
        }

        // Everything on the result has already been through the redactor, which is why
        // the evidence is written from it rather than from the raw stage outputs.
        store.RecordEvidence(id, result);

        return result with { CaseId = id };
    }

    /// <summary>
    /// Gathers Git evidence for the resolved frames, then redacts it.
    /// </summary>
    /// <remarks>
    /// Commit subjects, author names and diffs are captured text like any other. A
    /// connection string committed by a colleague is still a connection string, and
    /// Principle VIII does not stop applying because the text came from a repository
    /// rather than from a paste.
    /// </remarks>
    private static (IReadOnlyList<GitEvidence> Evidence, IReadOnlyList<CapNotice> Notices) GatherGitEvidence(
        Redactor redactor, string projectRoot, IReadOnlyList<Frame> frames, AnalysisOptions options)
    {
        if (!options.IncludeGit)
        {
            return ([], []);
        }

        var targets = new List<(string Path, int Line)>();
        foreach (var frame in frames)
        {
            if (frame.Resolved && frame.Line is { } line)
            {
                targets.Add((frame.ResolvedPath!, line));
            }
        }

        if (targets.Count == 0)
        {
            return ([], []);
        }

        var (evidence, notices) = GitEvidenceReader.Read(projectRoot, targets, new GitEvidenceOptions
        {
            Now = options.Now,
            RecencyWindow = options.RecencyWindow,
        });

        return (Redact(redactor, evidence), notices);
    }

    private static IReadOnlyList<GitEvidence> Redact(Redactor redactor, IReadOnlyList<GitEvidence> evidence)
    {
        var masked = new List<GitEvidence>(evidence.Count);

        foreach (var item in evidence)
        {
            masked.Add(item with
            {
                Attribution = item.Attribution is null ? null : item.Attribution with
                {
                    Author = redactor.Text(item.Attribution.Author),
                    Summary = redactor.Text(item.Attribution.Summary),
                },
                RecentCommits = item.RecentCommits
                    .Select(c => c with
                    {
                        Author = redactor.Text(c.Author),
                        Subject = redactor.Text(c.Subject),
                    })
                    .ToList(),
                WorkingChange = item.WorkingChange is null ? null : item.WorkingChange with
                {
                    Diff = redactor.Text(item.WorkingChange.Diff),
                },
            });
        }

        return masked;
    }

    /// <summary>Masks secrets in the verbatim text carried by each frame.</summary>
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
