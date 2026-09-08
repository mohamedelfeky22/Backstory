using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>One commit touching an implicated file inside the recency window.</summary>
public sealed record CommitSummary
{
    [JsonPropertyName("commit")]
    public required string Commit { get; init; }

    [JsonPropertyName("author")]
    public required string Author { get; init; }

    [JsonPropertyName("authored_at")]
    public required DateTimeOffset AuthoredAt { get; init; }

    [JsonPropertyName("subject")]
    public required string Subject { get; init; }
}
