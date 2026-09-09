using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>A file that differs between the snapshot before the run and the one after.</summary>
/// <remarks>
/// <b>Observed, not claimed.</b> This is read back from the working tree rather than taken
/// from the agent's account of its own edits, which can be wrong without lying — an edit
/// that failed, a file it meant to touch, a change it reverted.
/// <para>
/// It is also honest about what it cannot know: a file the <i>developer</i> edited while
/// the agent worked appears here too. Backstory cannot tell them apart and does not guess,
/// which is why the interface says "changed during the run" rather than naming an author.
/// </para>
/// </remarks>
public sealed record ChangedFile
{
    /// <summary>Relative to the project root, for display.</summary>
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    /// <summary>For opening in the developer's editor.</summary>
    [JsonPropertyName("absolute_path")]
    public required string AbsolutePath { get; init; }

    /// <summary>Created during the run — invisible to `git diff`, which is why `status` is allowlisted.</summary>
    [JsonPropertyName("is_new")]
    public required bool IsNew { get; init; }

    [JsonPropertyName("lines_added")]
    public required int LinesAdded { get; init; }

    [JsonPropertyName("lines_removed")]
    public required int LinesRemoved { get; init; }

    /// <summary>Unified diff text, or null when it could not be rendered.</summary>
    [JsonPropertyName("diff")]
    public string? Diff { get; init; }
}
