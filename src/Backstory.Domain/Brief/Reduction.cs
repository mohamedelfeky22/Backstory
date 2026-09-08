using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>What was dropped from a brief to fit its budget.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReductionKind>))]
public enum ReductionKind
{
    [JsonStringEnumMemberName("source_windows")] SourceWindows,
    [JsonStringEnumMemberName("recent_commits")] RecentCommits,
    [JsonStringEnumMemberName("working_diff")] WorkingDiff,
    [JsonStringEnumMemberName("low_ranked_suspects")] LowRankedSuspects,
    [JsonStringEnumMemberName("raw_input")] RawInput,
}

/// <summary>One reduction applied to fit the budget.</summary>
public sealed record Reduction
{
    [JsonPropertyName("what")]
    public required ReductionKind What { get; init; }

    /// <summary>
    /// Stated in the brief itself, not only in a log. The agent reading the brief is
    /// the party that needs to know its evidence is partial.
    /// </summary>
    [JsonPropertyName("detail")]
    public required string Detail { get; init; }
}
