using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>What sort of output was captured (FR-004).</summary>
/// <remarks>Values are wire data and must stay snake_case.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<CaptureKind>))]
public enum CaptureKind
{
    [JsonStringEnumMemberName("exception")] Exception,
    [JsonStringEnumMemberName("build")] Build,
    [JsonStringEnumMemberName("test")] Test,
    [JsonStringEnumMemberName("generic")] Generic,
}
