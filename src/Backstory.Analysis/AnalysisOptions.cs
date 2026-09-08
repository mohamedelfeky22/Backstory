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

    /// <summary>Whether to consult and record in the case store.</summary>
    public bool IncludeMemory { get; init; } = true;

    /// <summary>
    /// Where the case store lives. Null uses the default, one file per user.
    /// </summary>
    public string? StorePath { get; init; }
}
