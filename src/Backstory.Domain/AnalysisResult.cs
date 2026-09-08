using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>The root of everything Backstory produces for one case.</summary>
public sealed record AnalysisResult
{
    /// <summary>
    /// Version of the JSON output contract in contracts/analysis-output.schema.json.
    /// Bumped on any breaking change.
    /// </summary>
    public const int CurrentSchemaVersion = 2;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("project")]
    public required ProjectInfo Project { get; init; }

    [JsonPropertyName("kind")]
    public required CaptureKind Kind { get; init; }

    /// <summary>
    /// The captured text, redacted.
    /// </summary>
    /// <remarks>
    /// Retained for two reasons: FR-008's promise that a developer can always check
    /// what was parsed against what they supplied, and Build Spec Section 10, whose
    /// cases table records it. Redacted before it is stored or displayed, like every
    /// other piece of captured text.
    /// </remarks>
    [JsonPropertyName("raw_input")]
    public string RawInput { get; init; } = string.Empty;

    /// <summary>Absent for output carrying no exception; the schema allows omission.</summary>
    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CapturedError? Error { get; init; }

    [JsonPropertyName("frames")]
    public required IReadOnlyList<Frame> Frames { get; init; }

    [JsonPropertyName("windows")]
    public required IReadOnlyList<CodeWindow> Windows { get; init; }

    /// <summary>What Git knows about each implicated file. Empty when Git was skipped.</summary>
    [JsonPropertyName("git_evidence")]
    public IReadOnlyList<GitEvidence> GitEvidence { get; init; } = [];

    /// <summary>Resolved frames, ranked, each carrying the signals that placed it.</summary>
    [JsonPropertyName("suspects")]
    public IReadOnlyList<Suspect> Suspects { get; init; } = [];

    /// <summary>An earlier occurrence of this error in this project, if the store knows one.</summary>
    [JsonPropertyName("prior_occurrence")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PriorOccurrence? PriorOccurrence { get; init; }

    /// <summary>The signature this error was recorded under.</summary>
    [JsonPropertyName("signature")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ErrorSignature? Signature { get; init; }

    /// <summary>
    /// The identifier this case was recorded under, when it was recorded.
    /// </summary>
    /// <remarks>
    /// Carried so the delivery layer can attach a run to the case it belongs to. Null
    /// when memory was skipped or unavailable.
    /// </remarks>
    [JsonPropertyName("case_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CaseId { get; init; }

    /// <summary>
    /// Why case memory could not be used, when it could not be.
    /// </summary>
    /// <remarks>
    /// Its own field rather than a CapNotice: a notice means a cap fired and content
    /// was withheld, which is a different fact from a database being unreachable.
    /// Reusing the type would have made "we truncated your evidence" and "we could not
    /// remember this" indistinguishable to anything reading the document.
    /// </remarks>
    [JsonPropertyName("memory_unavailable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MemoryUnavailable { get; init; }

    [JsonPropertyName("redaction")]
    public required RedactionReport Redaction { get; init; }

    [JsonPropertyName("notices")]
    public required IReadOnlyList<CapNotice> Notices { get; init; }

    /// <summary>Drives the exit code: zero means exit 1 (FR-021).</summary>
    [JsonPropertyName("resolved_count")]
    public required int ResolvedCount { get; init; }

    /// <summary>
    /// Checks every frame invariant and that ResolvedCount agrees with the frames.
    /// Returns null when valid, or a description of the first violation.
    /// </summary>
    public string? Validate()
    {
        var resolved = 0;
        foreach (var frame in Frames)
        {
            var problem = frame.Validate();
            if (problem is not null)
            {
                return problem;
            }

            if (frame.Resolved)
            {
                resolved++;
            }
        }

        if (resolved != ResolvedCount)
        {
            return "resolved_count disagrees with the frames it counts";
        }

        // Principle VII, checked on the way out: no suspect may carry a score its
        // stated signals do not account for.
        foreach (var suspect in Suspects)
        {
            var problem = suspect.Validate();
            if (problem is not null)
            {
                return problem;
            }
        }

        return null;
    }
}
