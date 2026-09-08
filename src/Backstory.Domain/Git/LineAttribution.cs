using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Who last changed the failing line.</summary>
public sealed record LineAttribution
{
    [JsonPropertyName("commit")]
    public required string Commit { get; init; }

    /// <summary>Redacted before display, like any other captured text.</summary>
    [JsonPropertyName("author")]
    public required string Author { get; init; }

    [JsonPropertyName("authored_at")]
    public required DateTimeOffset AuthoredAt { get; init; }

    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    /// <summary>
    /// Git attributes an uncommitted line to the all-zero commit. Surfacing that as a
    /// fact is far more use to a developer than showing them a hash of zeroes.
    /// </summary>
    [JsonPropertyName("is_uncommitted")]
    public required bool IsUncommitted { get; init; }
}
