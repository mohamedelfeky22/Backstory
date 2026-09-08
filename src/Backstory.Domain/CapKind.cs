using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>An input limit that can fire (FR-027).</summary>
/// <remarks>
/// Each exists because Principle VIII requires that no single crafted line can
/// dominate the output, and because unbounded input is an unbounded memory path.
/// Values are wire data and must stay snake_case.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CapKind>))]
public enum CapKind
{
    [JsonStringEnumMemberName("total_input")] TotalInput,
    [JsonStringEnumMemberName("line_length")] LineLength,
    [JsonStringEnumMemberName("frame_count")] FrameCount,
    [JsonStringEnumMemberName("window_count")] WindowCount,
    [JsonStringEnumMemberName("file_size")] FileSize,

    /// <summary>The Git stage ran out of time before reaching every file.</summary>
    [JsonStringEnumMemberName("git_stage_budget")] GitStageBudget,

    /// <summary>A file's commit list was longer than the cap.</summary>
    [JsonStringEnumMemberName("commit_history")] CommitHistory,

    /// <summary>An uncommitted diff was larger than the cap.</summary>
    [JsonStringEnumMemberName("diff_size")] DiffSize,
}
