using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Uncommitted changes to an implicated file.</summary>
/// <remarks>
/// Staged changes count. A developer who has run <c>git add</c> still has uncommitted
/// work, and reporting otherwise would be wrong at exactly the moment they are
/// mid-fix and least able to tolerate a confusing answer.
/// </remarks>
public sealed record WorkingChange
{
    [JsonPropertyName("has_changes")]
    public required bool HasChanges { get; init; }

    /// <summary>
    /// The highest-weight signal in the system. A false positive here misranks
    /// everything below it.
    /// </summary>
    [JsonPropertyName("touches_failing_line")]
    public required bool TouchesFailingLine { get; init; }

    [JsonPropertyName("diff")]
    public required string Diff { get; init; }

    [JsonPropertyName("diff_truncated")]
    public required bool DiffTruncated { get; init; }
}
