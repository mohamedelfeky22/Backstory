namespace Backstory.Memory;

/// <summary>A project the developer has analysed something in.</summary>
/// <remarks>
/// Lives in the memory project rather than the domain because it describes a row in
/// the store, not a concept in the analysis. Nothing inner needs to know that projects
/// are remembered at all.
/// </remarks>
public sealed record ProjectSummary
{
    /// <summary>Normalised, and therefore lowercased on Windows. For matching, not display.</summary>
    public required string Root { get; init; }

    /// <summary>The folder's name with its original case. This is what a developer should see.</summary>
    public required string Name { get; init; }

    public string? DetectedLanguage { get; init; }

    public string? BuildSystem { get; init; }

    /// <summary>When something was last analysed here. Null when nothing ever was.</summary>
    public DateTimeOffset? LastUsedAt { get; init; }
}
