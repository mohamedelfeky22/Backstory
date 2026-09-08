using System.Text.Json;
using System.Text.Json.Nodes;
using Backstory.Ui;
using Json.Schema;

namespace Backstory.Tests;

/// <summary>The endpoints against `contracts/ui-api.md`, and the document against its schema.</summary>
/// <remarks>
/// <b>The screen must be a second way of reading the analysis, not a second source of
/// it.</b> `POST /api/analyze` returns the document `backstory --json` prints — the same
/// bytes, the same schema, the same version — and that is asserted here by evaluating
/// the response against the schema file on disk, exactly as the CLI's output is.
/// <para>
/// Research R7 refused a browser-shaped view model for this reason: a second shape would
/// be a second thing to keep in step, and the first time the two diverged every existing
/// test would still have passed while the screen showed something else.
/// </para>
/// </remarks>
public sealed class UiContractTests : IDisposable
{
    private static readonly JsonSchema Schema = AnalysisSchema.Contract;

    private const string Trace = """
        System.InvalidOperationException: Order 4417 not found
           at Sample.Orders.OrderService.Find(Int32 id) in /build/src/OrderService.cs:line 3
        """;

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-ui-" + Guid.NewGuid().ToString("N"));

    private readonly string _root;

    public UiContractTests()
    {
        _root = Path.Combine(_directory, "project");
        Directory.CreateDirectory(Path.Combine(_root, "src"));

        // A build file, because detection reports what it found rather than guessing
        // from source extensions — a directory of loose .cs files is not a project.
        File.WriteAllText(Path.Combine(_root, "Sample.csproj"), "<Project />");

        File.WriteAllText(
            Path.Combine(_root, "src", "OrderService.cs"),
            "class OrderService\n{\n    string Find(int id) => null!;\n}\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    private UiState State(bool chosen = true) =>
        new(Path.Combine(_directory, "cases.db"), chosen ? _root : null);

    private static JsonNode Parse(HandlerResponse response) =>
        JsonNode.Parse(response.Text) ?? throw new JsonException("the response was not JSON.");

    /// <summary>The response as the schema evaluator reads it.</summary>
    private static JsonElement Element(HandlerResponse response) =>
        JsonDocument.Parse(response.Text).RootElement.Clone();

    /// <summary>T033: the same document, held to the same published contract.</summary>
    [Fact]
    public void AnalyzeReturnsADocumentThatValidatesAgainstTheSchema()
    {
        var response = State().Analyze.Run(Body(Trace));

        Assert.Equal(200, response.Status);

        var evaluation = Schema.Evaluate(Element(response), new EvaluationOptions
        {
            // The default reports only that something was wrong. A contract test that
            // cannot say WHICH field drifted sends the reader back to a diff of a
            // thousand-line document.
            OutputFormat = OutputFormat.List,
        });

        Assert.True(evaluation.IsValid, Failures(evaluation));
    }

    /// <summary>The screen and the terminal read the same version of the same thing.</summary>
    [Fact]
    public void AnalyzeReturnsSchemaVersionTwo()
    {
        var document = Parse(State().Analyze.Run(Body(Trace)));

        Assert.Equal(2, document["schema_version"]!.GetValue<int>());
    }

    /// <summary>The captured text comes back, so the developer can check the parse (FR-020).</summary>
    [Fact]
    public void AnalyzeReturnsTheRawInputItWasGiven()
    {
        var document = Parse(State().Analyze.Run(Body(Trace)));

        Assert.Contains("Order 4417 not found", document["raw_input"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzeRefusesBeforeAProjectIsChosen()
    {
        var response = State(chosen: false).Analyze.Run(Body(Trace));

        Assert.Equal(400, response.Status);
        Assert.Contains("choose a project", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzeSaysSoWhenThereIsNothingToAnalyse()
    {
        Assert.Equal(400, State().Analyze.Run(Body("   ")).Status);
        Assert.Equal(400, State().Analyze.Run("{}").Status);
    }

    [Fact]
    public void AnUnreadableRequestIsRefusedRatherThanThrown()
    {
        var response = State().Analyze.Run("not json at all");

        Assert.Equal(400, response.Status);
        Assert.Contains("not readable", response.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A body over the cap is a 413 and not a 400.
    /// </summary>
    /// <remarks>
    /// The distinction matters to the person reading the screen: "that was too big" is
    /// actionable and "that request was not readable" sends them looking for a bug.
    /// </remarks>
    [Fact]
    public void ABodyOverTheCapIsRefusedAsTooLarge()
    {
        Assert.Equal(413, State().Analyze.Run(null).Status);
        Assert.Equal(413, State().Brief.Compose(null).Status);
    }

    /// <summary>Every answer is JSON, including the refusals.</summary>
    /// <remarks>
    /// The front end parses every response body it receives. An error that arrived as
    /// plain text would throw inside the fetch wrapper and be reported to the developer
    /// as a parse failure rather than as the sentence the handler wrote.
    /// </remarks>
    [Fact]
    public void EveryAnswerIsJson()
    {
        var state = State(chosen: false);

        HandlerResponse[] answers =
        [
            state.Analyze.Run(Body(Trace)),
            state.Brief.Compose(Body(Trace)),
            state.Cases.List(null),
            state.Projects.List(),
            state.Browse.List("no-such-folder-anywhere"),
            HandlerResponse.Error(403, "refused."),
            HandlerResponse.Error(404, "no such endpoint."),
        ];

        foreach (var answer in answers)
        {
            Assert.Equal("application/json; charset=utf-8", answer.ContentType);
            Assert.NotNull(JsonNode.Parse(answer.Text));
        }
    }

    /// <summary>A refusal is a sentence, never a stack trace or a path.</summary>
    /// <remarks>
    /// The product exists to read stack traces. Producing one of its own on a screen
    /// would be unhelpful, and would leak a path the caller had no business knowing.
    /// </remarks>
    [Fact]
    public void ARefusalCarriesASentenceAndNothingElse()
    {
        var response = HandlerResponse.Error(403, "refused.");
        var document = Parse(response);

        Assert.Equal("refused.", document["error"]!.GetValue<string>());
        Assert.Single(document.AsObject());
    }

    /// <summary>The security headers go on every response, body or not.</summary>
    [Fact]
    public void TheSecurityHeadersAreNamedInOnePlaceAndCoverTheContract()
    {
        var headers = ResponseWriter.SecurityHeaders;

        Assert.Equal("nosniff", headers["X-Content-Type-Options"]);
        Assert.Equal("no-referrer", headers["Referrer-Policy"]);
        Assert.Equal("no-store", headers["Cache-Control"]);

        var csp = headers["Content-Security-Policy"];

        // connect-src 'self' is what makes FR-031 hold inside the browser as well as
        // outside it: the page cannot fetch another origin even if something asked it to.
        Assert.Contains("default-src 'none'", csp, StringComparison.Ordinal);
        Assert.Contains("connect-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("*", csp, StringComparison.Ordinal);
    }

    /// <summary>A heartbeat is an empty 204, which is why it carries no content type.</summary>
    [Fact]
    public void AnEmptyAnswerHasNoBodyAndNoContentType()
    {
        var empty = HandlerResponse.Empty(204);

        Assert.Equal(204, empty.Status);
        Assert.Empty(empty.Body);
        Assert.Empty(empty.ContentType);
    }

    /// <summary>The brief the pinned action copies, composed from the same analysis.</summary>
    [Fact]
    public void BriefReturnsMarkdownAndItsTokenCount()
    {
        var document = Parse(State().Brief.Compose(Body(Trace)));

        Assert.Contains("Order 4417", document["markdown"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(document["estimated_tokens"]!.GetValue<int>() > 0);
        Assert.True(document["budget"]!.GetValue<int>() > 0);
        Assert.NotNull(document["within_budget"]);
        Assert.NotNull(document["redaction_count"]);
    }

    [Fact]
    public void BriefRefusesBeforeAProjectIsChosen() =>
        Assert.Equal(400, State(chosen: false).Brief.Compose(Body(Trace)).Status);

    /// <summary>`GET /api/projects` names the current project so the shell can reopen it.</summary>
    [Fact]
    public void ProjectsReportsTheCurrentRoot()
    {
        var document = Parse(State().Projects.List());

        Assert.Equal(_root, document["current"]!.GetValue<string>());
        Assert.NotNull(document["projects"]!.AsArray());
    }

    [Fact]
    public void ProjectsReportsNoCurrentRootOnAFirstRun()
    {
        var document = Parse(State(chosen: false).Projects.List());

        Assert.Null(document["current"]);
    }

    /// <summary>Choosing a folder answers with FR-002's confirmation, in structured form.</summary>
    [Fact]
    public void ChoosingAProjectAnswersWithWhatWasDetected()
    {
        var document = Parse(State(chosen: false).Projects.Choose(JsonSerializer.Serialize(new { root = _root })));

        Assert.Equal(_root, document["root"]!.GetValue<string>());
        Assert.Equal("CSharp", document["detected_language"]!.GetValue<string>());
        Assert.NotNull(document["is_git_working_tree"]);
    }

    /// <summary>FR-005: a folder that cannot be used says why, and does not become current.</summary>
    [Fact]
    public void AFolderThatCannotBeUsedSaysWhyAndChangesNothing()
    {
        var state = State(chosen: false);
        var missing = Path.Combine(_directory, "not-here");

        var response = state.Projects.Choose(JsonSerializer.Serialize(new { root = missing }));

        Assert.Equal(400, response.Status);
        Assert.Null(state.CurrentProjectRoot);
        Assert.NotEmpty(Parse(response)["error"]!.GetValue<string>());
    }

    [Fact]
    public void ChoosingNothingIsRefusedWithASentence()
    {
        Assert.Equal(400, State().Projects.Choose("{}").Status);
        Assert.Equal(400, State().Projects.Choose(null).Status);
        Assert.Equal(400, State().Projects.Choose("{").Status);
    }

    private static string Body(string text) => JsonSerializer.Serialize(new { text });

    private static string Failures(EvaluationResults evaluation) =>
        "the analysis document does not satisfy analysis-output.schema.json: " + string.Join("; ",
            (evaluation.Details ?? [])
                .Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));
}
