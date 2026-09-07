using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>
/// Source-generated serialisation for the analysis document.
/// </summary>
/// <remarks>
/// Native AOT forbids reflection-based serialisation: JsonSerializer.Serialize&lt;T&gt;
/// throws at runtime once trimmed. Declaring the shape here lets the source generator
/// emit the writer at compile time, which is both AOT-safe and faster.
/// <para>
/// WriteIndented is on because the JSON document is read by humans debugging the
/// corpus as often as by the corpus runner itself.
/// </para>
/// </remarks>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AnalysisResult))]
public sealed partial class AnalysisJsonContext : JsonSerializerContext
{
}
