using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>One invocation of the agent for one case, as it is recorded.</summary>
/// <remarks>
/// The record of what was shared and what came back. Principle VII wants a click-through
/// record of exactly what left the machine, and <see cref="BriefText"/> is it: the bytes
/// sent, kept for the life of the case, so the preview a developer read before sending
/// can be checked against what was actually sent.
/// <para>
/// A follow-up is a new record rather than a mutation of this one. Two runs, two rows,
/// two honest accounts.
/// </para>
/// </remarks>
public sealed record RunRecord
{
    [JsonPropertyName("id")]
    public required long Id { get; init; }

    [JsonPropertyName("case_id")]
    public required long CaseId { get; init; }

    /// <summary>The developer's label for the agent, as configured at the time.</summary>
    [JsonPropertyName("agent_label")]
    public string? AgentLabel { get; init; }

    /// <summary>The exact bytes sent. Redacted before it ever reached this record.</summary>
    [JsonPropertyName("brief_text")]
    public required string BriefText { get; init; }

    [JsonPropertyName("estimated_tokens")]
    public required int EstimatedTokens { get; init; }

    [JsonPropertyName("redaction_count")]
    public required int RedactionCount { get; init; }

    [JsonPropertyName("started_at")]
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Null while the run is still going.</summary>
    [JsonPropertyName("ended_at")]
    public DateTimeOffset? EndedAt { get; init; }

    /// <summary>Null until the run ends.</summary>
    [JsonPropertyName("outcome")]
    public RunOutcome? Outcome { get; init; }

    /// <summary>Null unless the process ran and exited on its own.</summary>
    [JsonPropertyName("exit_code")]
    public int? ExitCode { get; init; }

    /// <summary>At most 2 MB — the same bytes that were held in memory, never more.</summary>
    [JsonPropertyName("output_text")]
    public string? OutputText { get; init; }

    /// <summary>Read from the working tree after the run. Never composed.</summary>
    [JsonPropertyName("diff_text")]
    public string? DiffText { get; init; }

    /// <summary>Extracted from the agent's own closing output. Never summarised.</summary>
    [JsonPropertyName("explanation_text")]
    public string? ExplanationText { get; init; }
}
