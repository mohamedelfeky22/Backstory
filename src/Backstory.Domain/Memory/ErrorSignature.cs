using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>A stable identity for "this kind of error".</summary>
public sealed record ErrorSignature
{
    [JsonPropertyName("value")]
    public required string Value { get; init; }

    /// <summary>
    /// The normalised text that was hashed, kept so a developer can see WHY two errors
    /// were considered the same.
    /// </summary>
    /// <remarks>
    /// This is a Principle VII requirement rather than a debugging convenience. A
    /// recall claim the developer cannot check is a claim they must simply trust, and
    /// the product's whole argument is that it never asks for that.
    /// </remarks>
    [JsonPropertyName("normalised")]
    public required string Normalised { get; init; }
}
