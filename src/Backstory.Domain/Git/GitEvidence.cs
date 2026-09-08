using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Everything Git knows about one implicated file.</summary>
public sealed record GitEvidence
{
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    [JsonPropertyName("availability")]
    public required GitAvailability Availability { get; init; }

    /// <summary>Required whenever availability is not Available.</summary>
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    [JsonPropertyName("attribution")]
    public LineAttribution? Attribution { get; init; }

    [JsonPropertyName("recent_commits")]
    public IReadOnlyList<CommitSummary> RecentCommits { get; init; } = [];

    [JsonPropertyName("working_change")]
    public WorkingChange? WorkingChange { get; init; }

    /// <summary>
    /// Checks that an absence is always explained. Returns null when valid.
    /// </summary>
    public string? Validate()
    {
        if (Availability != GitAvailability.Available && string.IsNullOrWhiteSpace(Reason))
        {
            return $"git evidence for {Path} is {Availability} but carries no reason";
        }

        if (WorkingChange is { TouchesFailingLine: true, HasChanges: false })
        {
            return $"git evidence for {Path} claims the failing line changed but reports no changes";
        }

        return null;
    }
}
