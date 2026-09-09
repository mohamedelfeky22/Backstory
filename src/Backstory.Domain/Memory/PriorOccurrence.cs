using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>What the store remembers about this signature in this project.</summary>
public sealed record PriorOccurrence
{
    [JsonPropertyName("case_id")]
    public required long CaseId { get; init; }

    [JsonPropertyName("first_seen_at")]
    public required DateTimeOffset FirstSeenAt { get; init; }

    [JsonPropertyName("last_seen_at")]
    public required DateTimeOffset LastSeenAt { get; init; }

    [JsonPropertyName("occurrence_count")]
    public required int OccurrenceCount { get; init; }

    [JsonPropertyName("status")]
    public required CaseStatus Status { get; init; }

    /// <summary>
    /// What the agent said it did, the last time this error was solved here.
    /// </summary>
    /// <remarks>
    /// Populated in Week 4 from the explanation of a completed run against a case that
    /// somebody marked solved. Null when the error has been seen but never solved, or
    /// when the run that solved it said nothing — and null is rendered as "no record of
    /// what fixed it" rather than hidden, because an unexplained recall is worse than
    /// none.
    /// <para>
    /// It is the agent's own words, which makes it captured text: quoted on screen,
    /// wrapped inside the untrusted boundary in a brief, and never treated as instruction.
    /// </para>
    /// </remarks>
    [JsonPropertyName("resolution")]
    public string? Resolution { get; init; }

    /// <summary>
    /// The files that run changed, so "what was changed" is a fact rather than a claim.
    /// </summary>
    /// <remarks>
    /// Read back from the diff the run recorded — which was itself read from the working
    /// tree rather than taken from the agent's account of its own edits.
    /// <para>
    /// A file the agent <i>created</i> does not appear here: an untracked file has no diff
    /// to parse, and the run record keeps the diff rather than the file list. That is a
    /// known under-report and the safe direction to be wrong in — a recall that names
    /// fewer files than it should costs the developer a look, where one that named a file
    /// nothing touched would send them somewhere pointless.
    /// </para>
    /// </remarks>
    [JsonPropertyName("changed_files")]
    public IReadOnlyList<string> ChangedFiles { get; init; } = [];
}
