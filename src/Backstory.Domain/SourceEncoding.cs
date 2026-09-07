using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>How a source file's bytes were decoded.</summary>
/// <remarks>
/// Fallback means the bytes were not valid UTF-8 and were mapped byte-to-rune so the
/// window still renders - lossy but readable beats an error when a developer needs
/// to see their code. Values are wire data and must stay snake_case.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<SourceEncoding>))]
public enum SourceEncoding
{
    [JsonStringEnumMemberName("utf8")] Utf8,
    [JsonStringEnumMemberName("utf8-bom")] Utf8Bom,
    [JsonStringEnumMemberName("utf16le")] Utf16Le,
    [JsonStringEnumMemberName("utf16be")] Utf16Be,
    [JsonStringEnumMemberName("fallback")] Fallback,
}
