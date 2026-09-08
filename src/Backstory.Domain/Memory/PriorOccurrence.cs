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
    /// Null until Week 4. Agent runs supply the diff and explanation that make a
    /// recalled resolution genuinely useful; this week records that it happened.
    /// </summary>
    [JsonPropertyName("resolution")]
    public string? Resolution { get; init; }
}
