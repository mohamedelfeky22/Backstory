using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>
/// The developer's codebase: an absolute root plus what was detected about it.
/// </summary>
/// <remarks>
/// IsGitWorkingTree records the presence of a working tree only. No git command is
/// ever executed to determine it - Principle VI forbids running project commands,
/// and .git is right there on disk.
/// </remarks>
public sealed record ProjectInfo
{
    [JsonPropertyName("root")]
    public required string Root { get; init; }

    [JsonPropertyName("is_git_working_tree")]
    public required bool IsGitWorkingTree { get; init; }

    [JsonPropertyName("detected_language")]
    public Language? DetectedLanguage { get; init; }

    [JsonPropertyName("build_system")]
    public BuildSystem? BuildSystem { get; init; }

    /// <summary>
    /// Surfaced so a suspiciously small index is visible. A near-zero count almost
    /// always means the skip list ate the project.
    /// </summary>
    [JsonPropertyName("indexed_file_count")]
    public int IndexedFileCount { get; init; }
}
