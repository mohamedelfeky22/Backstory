using System.Text.Json;
using System.Text.Json.Nodes;
using Backstory.Agent;
using Backstory.Domain;
using Json.Schema;

namespace Backstory.Tests;

/// <summary>
/// The solution document is a contract, and its shape is asserted rather than assumed.
/// </summary>
/// <remarks>
/// The schema is <b>loaded from disk</b> and evaluated, exactly as the analysis document's
/// is. Restating a contract as a list of field names in a test is how the analysis schema
/// came to sit at version 1 declaring nothing about five properties the code was already
/// emitting: a hand-written list can check that required fields are present and cannot,
/// even in principle, notice a field that has appeared.
/// <para>
/// <c>additionalProperties: false</c> notices both directions at once, which is why adding
/// a property to the document means editing
/// <c>specs/004-agent-loop/contracts/solution.schema.json</c> in the same change.
/// </para>
/// </remarks>
public sealed class SolutionContractTests
{
    private static readonly JsonSchema Schema = AnalysisSchema.Solution;

    private static readonly DateTimeOffset Started = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private static SolutionRun Run(RunOutcome outcome = RunOutcome.Completed, int? exitCode = 0) => new()
    {
        Id = 7,
        AgentLabel = "Claude Code",
        Outcome = outcome,
        ExitCode = exitCode,
        StartedAt = Started,
        EndedAt = Started.AddMinutes(2),
        EstimatedTokens = 2606,
        RedactionCount = 1,
        DroppedBytes = 0,
    };

    private static JsonNode Serialise(SolutionDocument solution) =>
        JsonNode.Parse(JsonSerializer.Serialize(solution, AnalysisJsonContext.Default.SolutionDocument))!;

    private static void AssertValid(SolutionDocument solution)
    {
        var json = JsonSerializer.Serialize(solution, AnalysisJsonContext.Default.SolutionDocument);

        var evaluation = Schema.Evaluate(JsonDocument.Parse(json).RootElement, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
        });

        if (evaluation.IsValid)
        {
            return;
        }

        var violations = (evaluation.Details ?? [])
            .Where(detail => detail.Errors is { Count: > 0 })
            .SelectMany(detail => detail.Errors!.Select(error => $"{detail.InstanceLocation}: {error.Value}"));

        Assert.Fail("the solution document does not match its published schema: "
            + string.Join("; ", violations));
    }

    [Fact]
    public void ACompletedRunWithChangesMatchesTheSchema()
    {
        AssertValid(SolutionComposer.Compose(
            42,
            Run(),
            "System.NullReferenceException",
            [new ObservedChange("src/A.cs", "C:\\proj\\src\\A.cs", false, "@@ -1 +1 @@\n-a\n+b\n")],
            "It was a null return.\n"));
    }

    /// <summary>Every ending, because each fills the document differently.</summary>
    [Theory]
    [InlineData(RunOutcome.Completed, 0)]
    [InlineData(RunOutcome.Failed, 3)]
    [InlineData(RunOutcome.Stopped, null)]
    [InlineData(RunOutcome.FailedToStart, null)]
    public void EveryEndingProducesAValidDocument(RunOutcome outcome, int? exitCode)
    {
        AssertValid(SolutionComposer.Compose(
            42, Run(outcome, exitCode), "System.IOException", [], "Something happened.\n"));
    }

    [Fact]
    public void ARunWithNothingToShowStillMatchesTheSchema()
    {
        AssertValid(SolutionComposer.Compose(42, Run(), null, [], null));
    }

    [Fact]
    public void ACreatedFileWithNoDiffMatchesTheSchema()
    {
        AssertValid(SolutionComposer.Compose(
            42, Run(), null, [new ObservedChange("src/New.cs", "C:\\proj\\src\\New.cs", true, null)], "Added it.\n"));
    }

    /// <summary>
    /// The wire names are snake_case and stay that way.
    /// </summary>
    /// <remarks>
    /// Asserted directly as well as through the schema, because this is the rule most
    /// likely to be broken by a rename that looks like tidying: JSON property names are
    /// data, not identifiers, and a C# property renamed without its attribute would change
    /// what the interface is served.
    /// </remarks>
    [Fact]
    public void TheWireNamesAreSnakeCase()
    {
        var json = Serialise(SolutionComposer.Compose(
            42,
            Run(),
            "System.NullReferenceException",
            [new ObservedChange("src/A.cs", "C:\\proj\\src\\A.cs", true, null)],
            "Done.\n"))!.AsObject();

        Assert.True(json.ContainsKey("schema_version"));
        Assert.True(json.ContainsKey("case_id"));
        Assert.True(json.ContainsKey("changed_files"));

        var run = json["run"]!.AsObject();
        Assert.True(run.ContainsKey("agent_label"));
        Assert.True(run.ContainsKey("exit_code"));
        Assert.True(run.ContainsKey("estimated_tokens"));
        Assert.True(run.ContainsKey("dropped_bytes"));

        var file = json["changed_files"]!.AsArray()[0]!.AsObject();
        Assert.True(file.ContainsKey("absolute_path"));
        Assert.True(file.ContainsKey("is_new"));
        Assert.True(file.ContainsKey("lines_added"));
    }

    /// <summary>Enum values are the wire strings the schema declares, not C# names.</summary>
    [Fact]
    public void OutcomesAndNoticeKindsSerialiseAsTheirWireValues()
    {
        var json = Serialise(SolutionComposer.Compose(
            42, Run(RunOutcome.FailedToStart, null), null, [], null));

        Assert.Equal("failed_to_start", json["run"]!["outcome"]!.GetValue<string>());

        var kinds = json["notices"]!.AsArray().Select(n => n!["kind"]!.GetValue<string>()).ToList();

        Assert.Contains("no_changes", kinds);
    }
}
