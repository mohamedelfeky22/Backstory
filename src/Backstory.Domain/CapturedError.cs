using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>
/// An exception type and message, chained through Inner for the "---&gt;" sequences
/// .NET emits for inner exceptions.
/// </summary>
/// <remarks>
/// Message is redacted before it is ever displayed or serialised. Named
/// CapturedError rather than Error because it is captured data describing someone
/// else's failure, not a failure of Backstory itself.
/// </remarks>
public sealed record CapturedError
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("message")]
    public required string Message { get; init; }

    /// <summary>Absent when there is no inner exception; the schema allows omission.</summary>
    [JsonPropertyName("inner")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CapturedError? Inner { get; init; }
}
