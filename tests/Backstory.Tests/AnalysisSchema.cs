using Json.Schema;

namespace Backstory.Tests;

/// <summary>The published contract, loaded once.</summary>
/// <remarks>
/// The schema declares an <c>$id</c>, and the evaluator registers it globally under
/// that identity — so loading the same file a second time is an error rather than a
/// duplicate. Two test classes needing the contract is not a reason for two copies of
/// it, and one loader is the honest arrangement anyway: there is one description of an
/// analysis, and the terminal and the screen are held to the same one.
/// </remarks>
internal static class AnalysisSchema
{
    /// <summary>The contract itself, read from the file the specification ships.</summary>
    internal static JsonSchema Contract { get; } = JsonSchema.FromFile(Path.Combine(
        TestPaths.RepositoryRoot,
        "specs", "001-stack-trace-resolution", "contracts", "analysis-output.schema.json"));

    /// <summary>
    /// The solution document's contract, on the same terms.
    /// </summary>
    /// <remarks>
    /// A second document, not a second description of the first: it carries a run and
    /// references its case by id rather than restating the analysis. Loaded here for the
    /// same reason the analysis schema is — one loader, because the <c>$id</c> registers
    /// globally and because there is one description of a solution.
    /// </remarks>
    internal static JsonSchema Solution { get; } = JsonSchema.FromFile(Path.Combine(
        TestPaths.RepositoryRoot,
        "specs", "004-agent-loop", "contracts", "solution.schema.json"));
}
