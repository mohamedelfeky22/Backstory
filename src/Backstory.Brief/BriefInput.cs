using Backstory.Domain;

namespace Backstory.Brief;

/// <summary>Everything the composer needs to write a brief.</summary>
/// <remarks>
/// All data, including the instant. Composition is a pure function of this record,
/// which is what lets the untrusted-content boundary and the budget-reduction policy
/// be tested from a string with no filesystem, repository or clock in sight.
/// </remarks>
public sealed record BriefInput
{
    public required AnalysisResult Result { get; init; }

    /// <summary>The instant the analysis was run at. An input, never a clock read.</summary>
    public required DateTimeOffset Now { get; init; }

    public int Budget { get; init; } = TokenEstimator.DefaultBudget;

    /// <summary>A prior occurrence of this error, when the store knows of one.</summary>
    public PriorOccurrence? PriorOccurrence { get; init; }
}

/// <summary>
/// How much detail a composition pass should include.
/// </summary>
/// <remarks>
/// The reducer tightens these until the brief fits. Expressing reduction as a detail
/// level rather than as text surgery means every pass produces a well-formed
/// document: there is no state in which the brief is half-edited.
/// </remarks>
internal sealed record BriefDetail
{
    internal int MaxSuspects { get; init; } = int.MaxValue;

    internal int MaxSourceWindows { get; init; } = int.MaxValue;

    internal bool IncludeRecentCommits { get; init; } = true;

    internal bool IncludeWorkingDiff { get; init; } = true;

    /// <summary>
    /// Keep only the hunk covering the failing line. That hunk is the evidence behind
    /// the highest-weight signal, so it survives almost everything else.
    /// </summary>
    internal bool WorkingDiffFailingHunkOnly { get; init; }

    internal bool IncludeRawInput { get; init; } = true;
}
