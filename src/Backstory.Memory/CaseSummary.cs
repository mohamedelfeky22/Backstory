using Backstory.Domain;

namespace Backstory.Memory;

/// <summary>One line of the recent-cases list.</summary>
/// <remarks>
/// Deliberately not the whole case. The list exists so a developer can recognise an
/// error they saw earlier and reopen it; the evidence arrives when they do, by
/// re-analysing, rather than being carried around in a list they may never click.
/// </remarks>
public sealed record CaseSummary
{
    public required long Id { get; init; }

    public required string Kind { get; init; }

    public string? ErrorType { get; init; }

    /// <summary>Redacted before it ever reached the store.</summary>
    public string? ErrorMessage { get; init; }

    public required CaseStatus Status { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>How many times this signature has been seen in this project.</summary>
    public required int OccurrenceCount { get; init; }
}
