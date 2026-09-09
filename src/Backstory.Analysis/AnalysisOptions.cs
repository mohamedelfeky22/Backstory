using Backstory.Domain;

namespace Backstory.Analysis;

/// <summary>Configures one analysis.</summary>
/// <remarks>
/// Every member is data. Nothing here knows about options parsing, terminals, or
/// exit codes - Backstory.Cli translates those into this record and translates the
/// result back out.
/// </remarks>
public sealed record AnalysisOptions
{
    /// <summary>The directory frames are resolved against.</summary>
    public required string ProjectRoot { get; init; }

    /// <summary>The captured output, already read into memory by the caller.</summary>
    public required string Input { get; init; }

    /// <summary>Source lines to show either side of a failing line.</summary>
    public int Context { get; init; } = Limits.DefaultContext;

    /// <summary>
    /// The instant this analysis is being run at.
    /// </summary>
    /// <remarks>
    /// An input, never a clock read. Two Section 5.1 signals are time-relative, so the
    /// analysis cannot be a pure function of the project and the trace alone. Passing
    /// the instant in keeps determinism testable - the same trace, project and instant
    /// always produce the same bytes (FR-035) - and means a slow run cannot produce
    /// internally inconsistent timings, because every relative phrase derives from one
    /// reading rather than several.
    /// </remarks>
    public required DateTimeOffset Now { get; init; }

    /// <summary>Whether to gather Git evidence at all.</summary>
    public bool IncludeGit { get; init; } = true;

    /// <summary>How far back to look for commits. Build Spec 5.1 default is 7 days.</summary>
    public TimeSpan RecencyWindow { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Extra literals and patterns to redact. Additive only (FR-034).</summary>
    public IReadOnlyList<string> DenyList { get; init; } = [];

    /// <summary>Whether to open the case store at all.</summary>
    /// <remarks>
    /// False means no recall and no record: the analysis is computed from the paste and
    /// the repository alone. That is what <c>--no-memory</c> asks for, and what a test
    /// isolating the pipeline from a developer's own history wants.
    /// </remarks>
    public bool IncludeMemory { get; init; } = true;

    /// <summary>Whether this analysis writes a case of its own.</summary>
    /// <remarks>
    /// Separate from <see cref="IncludeMemory"/>, because reading history and writing a
    /// case are different acts and there is a real caller for each combination. Composing
    /// a brief for an analysis already on screen must <b>not</b> record a second case —
    /// that would inflate every count the store is later asked about, for pressing a
    /// button — but it must still recall what fixed this error last time, because carrying
    /// that to the agent (FR-034) is most of what case memory is for.
    /// <para>
    /// Conflating the two is not hypothetical: it shipped, and the brief the agent actually
    /// received quietly lost its "Seen before" section while every test still passed. The
    /// prior occurrence is also a ranking signal, so turning the store off to avoid a write
    /// silently changed the order of the suspects too.
    /// </para>
    /// </remarks>
    public bool RecordCase { get; init; } = true;

    /// <summary>
    /// Where the case store lives. Null uses the default, one file per user.
    /// </summary>
    public string? StorePath { get; init; }
}
