using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>The document handed to an agent.</summary>
public sealed record Brief
{
    [JsonPropertyName("markdown")]
    public required string Markdown { get; init; }

    /// <summary>Always described as an estimate. See research R7.</summary>
    [JsonPropertyName("estimated_tokens")]
    public required int EstimatedTokens { get; init; }

    [JsonPropertyName("budget")]
    public required int Budget { get; init; }

    [JsonPropertyName("within_budget")]
    public required bool WithinBudget { get; init; }

    [JsonPropertyName("reductions")]
    public required IReadOnlyList<Reduction> Reductions { get; init; }

    [JsonPropertyName("redaction_count")]
    public required int RedactionCount { get; init; }

    [JsonPropertyName("path")]
    public string? Path { get; init; }
}
