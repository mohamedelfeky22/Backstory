using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Programming language detected at a project root.</summary>
/// <remarks>Values are wire data and must stay snake_case.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<Language>))]
public enum Language
{
    [JsonStringEnumMemberName("csharp")] CSharp,
    [JsonStringEnumMemberName("go")] Go,
    [JsonStringEnumMemberName("javascript")] JavaScript,
    [JsonStringEnumMemberName("typescript")] TypeScript,
    [JsonStringEnumMemberName("python")] Python,
    [JsonStringEnumMemberName("java")] Java,
    [JsonStringEnumMemberName("rust")] Rust,
}
