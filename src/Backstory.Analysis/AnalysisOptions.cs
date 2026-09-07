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
}
