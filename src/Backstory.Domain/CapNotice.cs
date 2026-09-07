using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Records that a cap fired.</summary>
/// <remarks>
/// Caps are never applied silently. A truncated analysis that says it was truncated
/// is honest; one that does not is misleading (Principle VII).
/// </remarks>
public sealed record CapNotice
{
    [JsonPropertyName("cap")]
    public required CapKind Cap { get; init; }

    [JsonPropertyName("limit")]
    public required long Limit { get; init; }

    [JsonPropertyName("detail")]
    public required string Detail { get; init; }
}
