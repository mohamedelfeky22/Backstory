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
/// <para>
/// Nulls are deliberately NOT dropped globally. The schema marks file_ref, line,
/// resolved_path and unresolved_reason as required on every frame, so an unresolved
/// frame must carry them as explicit nulls. Omitting them would make an unresolved
/// frame indistinguishable from a malformed one - precisely the silent gap the frame
/// invariant exists to prevent. Only the two genuinely optional fields opt out
/// individually.
/// </para>
/// </remarks>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AnalysisResult))]

// Evidence payloads for the case store. Each is declared because Native AOT forbids
// the reflection-based overloads, and a store that silently failed to serialise would
// leave a case recorded with nothing attached to it.
[JsonSerializable(typeof(IReadOnlyList<CodeWindow>))]
[JsonSerializable(typeof(IReadOnlyList<GitEvidence>))]
[JsonSerializable(typeof(IReadOnlyList<Suspect>))]

// Week 4. The agent profile is stored as JSON in projects.agent_profile_json, and the
// run and solution documents are served to the interface. Declared here for the same
// reason as the evidence payloads above: under AOT the reflection-based overloads
// throw, and a profile that silently failed to serialise would leave a developer's
// configured agent quietly forgotten between sessions.
[JsonSerializable(typeof(AgentProfile))]
[JsonSerializable(typeof(RunRecord))]
[JsonSerializable(typeof(SolutionDocument))]
public sealed partial class AnalysisJsonContext : JsonSerializerContext
{
}
