using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>The root of everything Backstory produces for one case.</summary>
public sealed record AnalysisResult
{
    /// <summary>
    /// Version of the JSON output contract in contracts/analysis-output.schema.json.
    /// Bumped on any breaking change.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("project")]
    public required ProjectInfo Project { get; init; }

    [JsonPropertyName("kind")]
    public required CaptureKind Kind { get; init; }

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
