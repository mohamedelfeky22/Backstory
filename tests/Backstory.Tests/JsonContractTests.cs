using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Backstory.Analysis;
using Backstory.Domain;
using Json.Schema;

namespace Backstory.Tests;

/// <summary>
/// The JSON document is a contract with the corpus runner, so its shape is asserted
/// rather than assumed.
/// </summary>
/// <remarks>
/// These exist because a global WhenWritingNull setting once dropped four
/// schema-required fields from unresolved frames. Nothing caught it: every field was
/// present on the resolved frames anyone happened to look at, and an unresolved frame
/// silently lost the very field that explains why it did not resolve.
/// <para>
/// The schema is <b>loaded from disk</b> and evaluated, rather than restated here as
/// lists of field names. Restating it was how the contract came to sit at version 1
/// declaring nothing about <c>git_evidence</c>, <c>suspects</c>, <c>signature</c>,
/// <c>prior_occurrence</c> or <c>memory_unavailable</c> while the code emitted all
/// five — the hand-written list checked that required fields were present and could
/// not, even in principle, notice a field that had appeared. A schema with
/// <c>additionalProperties: false</c> notices both directions at once.
/// </para>
/// </remarks>
public sealed class JsonContractTests : IDisposable
{
    /// <summary>A fixed instant, so tests are not at the mercy of the clock.</summary>
    private static readonly DateTimeOffset TestClock = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The contract itself, read from the file the specification ships.</summary>
    private static readonly JsonSchema Schema = JsonSchema.FromFile(Path.Combine(
        TestPaths.RepositoryRoot,
        "specs", "001-stack-trace-resolution", "contracts", "analysis-output.schema.json"));

    private const string MixedTrace = """
        System.NullReferenceException: boom
           at App.OrderService.Go(Order o) in C:/build/src/OrderService.cs:line 3
           at System.Linq.Enumerable.First[T](IEnumerable`1 source)
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "backstory-json-" + Guid.NewGuid().ToString("N"));

    public JsonContractTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(
            Path.Combine(_root, "src", "OrderService.cs"),
            "class OrderService\n{\n    void Go() { }\n}\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Json(
        string input, string? projectRoot = null, bool includeGit = false, bool includeMemory = false)
    {
        var result = AnalysisPipeline.Run(new AnalysisOptions
        {
            ProjectRoot = projectRoot ?? _root,
            Input = input,
            Context = 2,
            Now = TestClock,
            IncludeGit = includeGit,
            IncludeMemory = includeMemory,

            // Never the developer's real store, even when memory is on.
            StorePath = Path.Combine(_root, "store", "cases.db"),
        });

        return JsonSerializer.Serialize(result, AnalysisJsonContext.Default.AnalysisResult);
    }

    /// <summary>
    /// Serialises a trace with one frame that resolves and one that cannot, so both
    /// branches of the frame invariant appear in a single document.
    /// </summary>
    private JsonElement Serialise(string input) =>
        JsonDocument.Parse(Json(input)).RootElement.Clone();

    /// <summary>Evaluates a document against the schema and reports every violation.</summary>
    private static void AssertValid(string json, string what)
    {
        var evaluation = Schema.Evaluate(JsonDocument.Parse(json).RootElement, new EvaluationOptions
        {
            // The default reports only that something was wrong. A contract test that
            // cannot say WHICH field drifted sends the reader back to a diff of a
            // thousand-line document.
            OutputFormat = OutputFormat.List,
        });

        if (evaluation.IsValid)
        {
            return;
        }

        var report = new StringBuilder($"{what} does not satisfy analysis-output.schema.json:");

        foreach (var detail in evaluation.Details ?? [])
        {
            if (detail.Errors is not { Count: > 0 } errors)
            {
                continue;
            }

            foreach (var error in errors)
            {
                report.Append(CultureInfo.InvariantCulture, $"\n  {detail.InstanceLocation}: {error.Value}");
            }
        }

        Assert.Fail(report.ToString());
    }

    /// <summary>
    /// The gate: every document the product can emit satisfies the published contract.
    /// </summary>
    /// <remarks>
    /// Several shapes, because the ways a document can drift are not all reachable
    /// from one input. A trace with no error carries no <c>error</c> object; a trace
    /// that resolves nothing carries no windows; the Git stage adds two whole arrays
    /// that a run with <c>--no-git</c> would never exercise.
    /// </remarks>
    [Fact]
    public void EveryEmittedDocumentSatisfiesTheSchema()
    {
        AssertValid(Json(MixedTrace), "a trace with a resolved and an unresolved frame");
        AssertValid(Json("no stack trace here at all"), "output carrying no exception");
        AssertValid(Json(""), "empty input");
        AssertValid(
            Json("System.InvalidOperationException: nothing resolves here\n   at Nowhere.Nothing()"),
            "a trace resolving no frames");
    }

    /// <summary>
    /// The same gate with case memory on, which is where the contract last drifted.
    /// </summary>
    /// <remarks>
    /// <c>signature</c>, <c>prior_occurrence</c>, <c>case_id</c> and
    /// <c>memory_unavailable</c> were all being emitted against a schema that declared
    /// none of them and forbade extras. Two runs, because the second is the one that
    /// finds a prior occurrence and so carries the object the first could not.
    /// </remarks>
    [Fact]
    public void ADocumentCarryingCaseMemorySatisfiesTheSchema()
    {
        var first = Json(MixedTrace, includeMemory: true);
        AssertValid(first, "the first occurrence of an error");

        Assert.Contains("\"case_id\"", first, StringComparison.Ordinal);
        Assert.Contains("\"signature\"", first, StringComparison.Ordinal);
        Assert.DoesNotContain("\"prior_occurrence\"", first, StringComparison.Ordinal);

        var second = Json(MixedTrace, includeMemory: true);
        AssertValid(second, "a repeat occurrence carrying a prior");

        Assert.Contains("\"prior_occurrence\"", second, StringComparison.Ordinal);
    }

    /// <summary>The same gate with the Git stage running, which adds most of the document.</summary>
    [Fact]
    public void ADocumentCarryingGitEvidenceSatisfiesTheSchema()
    {
        using var repo = new GitRepositoryFixture();
        Assert.True(repo.GitAvailable, "git is not on PATH; this test is about the git stage.");

        repo.Write("src/OrderService.cs", "class OrderService\n{\n    void Go() { }\n}\n");
        repo.Commit("initial");

        // Uncommitted, so the working-change branch and the null authored_at of an
        // uncommitted attribution are both in the document being validated.
        repo.Write("src/OrderService.cs", "class OrderService\n{\n    void Go() { throw null!; }\n}\n");

        var json = Json(
            "System.NullReferenceException: boom\n"
            + "   at App.OrderService.Go(Order o) in C:/build/src/OrderService.cs:line 3\n",
            repo.Root,
            includeGit: true);

        Assert.Contains("\"git_evidence\"", json, StringComparison.Ordinal);
        AssertValid(json, "a document carrying git evidence");
    }

    /// <summary>
    /// A schema is only a gate if it rejects. This proves the evaluation is live
    /// rather than passing everything handed to it.
    /// </summary>
    /// <remarks>
    /// The failure mode being guarded against is a validator that silently accepts —
    /// a mistyped path, an empty schema, a library configured to annotate rather than
    /// assert. Every test above would still be green, and the contract would be
    /// unguarded again without anything changing colour.
    /// </remarks>
    [Fact]
    public void TheSchemaRejectsADocumentThatDrifts()
    {
        var document = JsonNode.Parse(Json(MixedTrace))!.AsObject();

        document["an_undeclared_field"] = "this is exactly the drift the hand-written list could not see";

        Assert.False(
            Schema.Evaluate(Element(document)).IsValid,
            "the schema accepted an undeclared root property; additionalProperties is not being enforced.");

        var missingRequired = JsonNode.Parse(Json(MixedTrace))!.AsObject();
        missingRequired.Remove("resolved_count");

        Assert.False(
            Schema.Evaluate(Element(missingRequired)).IsValid,
            "the schema accepted a document missing a required property.");
    }

    /// <summary>Re-parses a mutated document back into what the evaluator reads.</summary>
    private static JsonElement Element(JsonNode node) =>
        JsonDocument.Parse(node.ToJsonString()).RootElement;

    /// <summary>
    /// The invariant asserted on the wire rather than only in memory: exactly one of
    /// resolved_path and unresolved_reason is non-null on every frame.
    /// </summary>
    /// <remarks>
    /// Kept as a hand-written assertion because JSON Schema cannot express it. The
    /// schema requires both fields to be present and permits either to be null; that
    /// exactly one of them is set is a rule about meaning, not shape.
    /// </remarks>
    [Fact]
    public void FrameInvariantHoldsOnTheWire()
    {
        foreach (var frame in Serialise(MixedTrace).GetProperty("frames").EnumerateArray())
        {
            var hasPath = frame.GetProperty("resolved_path").ValueKind != JsonValueKind.Null;
            var hasReason = frame.GetProperty("unresolved_reason").ValueKind != JsonValueKind.Null;

            Assert.True(
                hasPath != hasReason,
                $"frame {frame.GetProperty("ordinal")} sets both or neither of resolved_path and unresolved_reason");

            Assert.Equal(hasPath, frame.GetProperty("is_user_code").GetBoolean());
        }
    }

    /// <summary>
    /// The regression that prompted this file: required fields survive as explicit
    /// nulls on an unresolved frame rather than being omitted.
    /// </summary>
    /// <remarks>
    /// The schema now enforces this — <c>required</c> is about presence, and a null is
    /// present. It is stated separately anyway because the schema would still be
    /// satisfied if someone marked the four fields optional, and the whole point is
    /// that an unresolved frame must not be able to look like a malformed one.
    /// </remarks>
    [Fact]
    public void AnUnresolvedFrameKeepsItsNullsRatherThanOmittingThem()
    {
        var frames = Serialise(MixedTrace).GetProperty("frames").EnumerateArray().ToList();
        var unresolved = frames.Single(f => f.GetProperty("resolved_path").ValueKind == JsonValueKind.Null);

        foreach (var field in new[] { "file_ref", "line", "resolved_path", "unresolved_reason" })
        {
            Assert.True(unresolved.TryGetProperty(field, out _), $"an unresolved frame omitted {field}");
        }

        Assert.NotEqual(JsonValueKind.Null, unresolved.GetProperty("unresolved_reason").ValueKind);
    }

    /// <summary>
    /// Nulls are kept for required fields, but the fields the schema marks optional
    /// may still be omitted entirely.
    /// </summary>
    [Fact]
    public void OptionalFieldsMayBeOmitted()
    {
        var root = Serialise("no stack trace here at all");

        Assert.False(root.TryGetProperty("error", out _));

        // Memory is off in these runs, so the case it would have recorded has no id.
        Assert.False(root.TryGetProperty("case_id", out _));
    }
}
