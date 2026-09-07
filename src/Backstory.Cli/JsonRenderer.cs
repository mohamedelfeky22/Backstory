using System.Text.Json;
using Backstory.Domain;

namespace Backstory.Cli;

/// <summary>Writes the machine-readable analysis document.</summary>
/// <remarks>
/// The stable contract the corpus runner consumes; see
/// contracts/analysis-output.schema.json. Property names and enum values are
/// snake_case wire data, fixed by that schema rather than by C# convention.
/// <para>
/// Serialisation goes through the source-generated context because Native AOT
/// forbids the reflection-based overloads.
/// </para>
/// </remarks>
internal static class JsonRenderer
{
    internal static void Write(TextWriter output, AnalysisResult result)
    {
        var problem = result.Validate();
        if (problem is not null)
        {
            // Emitting a document that violates its own schema would be worse than
            // emitting nothing: the corpus runner would consume it happily.
            throw new InvalidOperationException($"refusing to emit an invalid analysis: {problem}");
        }

        output.WriteLine(JsonSerializer.Serialize(result, AnalysisJsonContext.Default.AnalysisResult));
    }
}
