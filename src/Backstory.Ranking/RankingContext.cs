using Backstory.Domain;

namespace Backstory.Ranking;

/// <summary>Everything the ranker needs beyond the frames themselves.</summary>
/// <remarks>
/// Every field is data, and the instant is one of them. Ranking is a pure function of
/// this record plus the frames and the evidence, which is what lets the whole scorer
/// be tested without a repository, a clock or a filesystem.
/// </remarks>
public sealed record RankingContext
{
    /// <summary>The instant the analysis is being run at. An input, never a clock read.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>
    /// How recent a commit must be to count as "just committed". Build Spec 5.1 says
    /// 24 hours.
    /// </summary>
    public TimeSpan RecentCommitWindow { get; init; } = TimeSpan.FromHours(24);

    /// <summary>
    /// When a dependency manifest was last committed, if known. A file whose last
    /// commit predates this has had something underneath it change.
    /// </summary>
    public DateTimeOffset? DependencyLastChangedAt { get; init; }

    /// <summary>
    /// A prior occurrence of this error in this project, from the case store. Null
    /// until case memory exists.
    /// </summary>
    public PriorOccurrence? PriorOccurrence { get; init; }
}
