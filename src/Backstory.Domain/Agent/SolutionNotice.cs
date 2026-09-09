using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>One absence, with a sentence a developer can act on.</summary>
public sealed record SolutionNotice
{
    [JsonPropertyName("kind")]
    public required SolutionNoticeKind Kind { get; init; }

    /// <summary>Never a stack trace, never a raw exception message.</summary>
    [JsonPropertyName("message")]
    public required string Message { get; init; }
}
