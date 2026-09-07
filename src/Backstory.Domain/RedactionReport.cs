using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Proof of what was withheld.</summary>
/// <remarks>
/// Count is reported even when zero, so "nothing was withheld" is an affirmative
/// statement rather than an absence the reader has to infer (Principle VII).
/// </remarks>
public sealed record RedactionReport
{
    [JsonPropertyName("count")]
    public required int Count { get; init; }

    [JsonPropertyName("by_kind")]
    public required IReadOnlyDictionary<string, int> ByKind { get; init; }
}
