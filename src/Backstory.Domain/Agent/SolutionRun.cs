using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>The run a solution is describing, as the interface is served it.</summary>
public sealed record SolutionRun
{
    [JsonPropertyName("id")]
    public required long Id { get; init; }

    /// <summary>The developer's own label for the agent, as configured at the time.</summary>
    [JsonPropertyName("agent_label")]
    public required string AgentLabel { get; init; }

    /// <summary>Four endings, and only one of them has an exit code.</summary>
    [JsonPropertyName("outcome")]
    public required RunOutcome Outcome { get; init; }

    /// <summary>Null unless the process ran and exited on its own.</summary>
    [JsonPropertyName("exit_code")]
    public int? ExitCode { get; init; }

    [JsonPropertyName("started_at")]
    public required DateTimeOffset StartedAt { get; init; }

    [JsonPropertyName("ended_at")]
    public DateTimeOffset? EndedAt { get; init; }

    /// <summary>What was shown to the developer before anything was sent.</summary>
    [JsonPropertyName("estimated_tokens")]
    public required int EstimatedTokens { get; init; }

    [JsonPropertyName("redaction_count")]
    public required int RedactionCount { get; init; }

    /// <summary>Output discarded from the 2 MB bound. Non-zero means a notice is present.</summary>
    [JsonPropertyName("dropped_bytes")]
    public required long DroppedBytes { get; init; }
}
