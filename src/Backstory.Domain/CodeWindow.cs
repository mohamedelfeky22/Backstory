using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>The source around a resolved user-code frame.</summary>
/// <remarks>
/// Only user-code frames get one: reading a window for framework code would be noise
/// the developer did not write and cannot change.
/// </remarks>
public sealed record CodeWindow
{
    [JsonPropertyName("frame_ordinal")]
    public required int FrameOrdinal { get; init; }

    /// <summary>
    /// On-disk casing preserved, not the case-folded form the index uses for lookup.
    /// </summary>
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    [JsonPropertyName("start_line")]
    public required int StartLine { get; init; }

    [JsonPropertyName("end_line")]
    public required int EndLine { get; init; }

    /// <summary>The failing line, marked distinctly when rendered (FR-016).</summary>
    [JsonPropertyName("focus_line")]
    public required int FocusLine { get; init; }

    [JsonPropertyName("lines")]
    public required IReadOnlyList<SourceLine> Lines { get; init; }

    /// <summary>
    /// FocusLine exceeds the file's length - the file was edited after the crash.
    /// The window shows the file's tail instead of failing (FR-015).
    /// </summary>
    [JsonPropertyName("beyond_eof")]
    public required bool BeyondEof { get; init; }

    [JsonPropertyName("encoding")]
    public required SourceEncoding Encoding { get; init; }
}
