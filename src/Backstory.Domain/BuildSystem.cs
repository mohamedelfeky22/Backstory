using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>How a project is built.</summary>
/// <remarks>Values are wire data and must stay snake_case.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<BuildSystem>))]
public enum BuildSystem
{
    [JsonStringEnumMemberName("dotnet")] DotNet,
    [JsonStringEnumMemberName("go_mod")] GoMod,
    [JsonStringEnumMemberName("npm")] Npm,
    [JsonStringEnumMemberName("maven")] Maven,
    [JsonStringEnumMemberName("gradle")] Gradle,
    [JsonStringEnumMemberName("cargo")] Cargo,
    [JsonStringEnumMemberName("pip")] Pip,
}
