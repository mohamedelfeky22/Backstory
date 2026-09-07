using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>One numbered line of source within a window.</summary>
/// <remarks>Text is redacted before display or serialisation.</remarks>
public sealed record SourceLine
{
    [JsonPropertyName("number")]
    public required int Number { get; init; }

    [JsonPropertyName("text")]
    public required string Text { get; init; }
}
