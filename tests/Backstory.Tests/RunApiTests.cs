using System.Text.Json.Nodes;
using Backstory.Domain;
using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>The run surface, against `contracts/run-api.md`.</summary>
/// <remarks>
/// The endpoints that hand a case to a program with permission to edit code. What is
/// asserted here is mostly what they <b>refuse</b>: no project, no agent, no case, a
/// second run for a case that already has one. Each is a way the loop could start
/// something it should not have.
/// </remarks>
public sealed class RunApiTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-run-" + Guid.NewGuid().ToString("N"));

    private readonly string _root;

    public RunApiTests()
    {
        _root = Path.Combine(_directory, "project");
        Directory.CreateDirectory(Path.Combine(_root, "src"));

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
        }
    }

    private string StorePath => Path.Combine(_directory, "cases.db");

    private UiState State(string? root) => new(StorePath, root);

    private long RecordCase()
    {
        using var store = new CaseStore(StorePath);

        var id = store.Record(new CaseRecord
        {
            ProjectRoot = _root,
            Signature = new ErrorSignature { Value = "sig-run", Normalised = "boom" },
            Kind = CaptureKind.Exception,
            ErrorType = "System.NullReferenceException",
            RawInput = "System.NullReferenceException: boom\n"
                + "   at OrderService.Find(Int32 id) in " + Path.Combine(_root, "src", "OrderService.cs") + ":line 3\n",
            At = Now,
        });

        return id!.Value;
    }

    private static JsonNode Body(HandlerResponse response) => JsonNode.Parse(response.Text)!;

    [Fact]
    public void StartingWithNoProjectIsRefused()
    {
        var response = State(null).Run.Start("{\"case_id\":1}");

        Assert.Equal(400, response.Status);
    }

    /// <summary>No agent configured is a supported state, and this is what it looks like.</summary>
    [Fact]
    public void StartingWithNoAgentIsRefusedWithAReason()
    {
        var caseId = RecordCase();

        var response = State(_root).Run.Start($"{{\"case_id\":{caseId}}}");

        Assert.Equal(400, response.Status);
        Assert.Contains("no agent", Body(response)["error"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ARequestNamingNoCaseIsRefused()
    {
        Assert.Equal(400, State(_root).Run.Start("{}").Status);
    }

    [Fact]
    public void UnreadableJsonIsRefusedRatherThanThrowing()
    {
        Assert.Equal(400, State(_root).Run.Start("{not json").Status);
    }

    /// <summary>
    /// A property of the wrong JSON type is a bad request, not a broken interface.
    /// </summary>
    /// <remarks>
    /// Found by driving the real host rather than by a test: <c>GetString()</c> on a
    /// non-string element throws <c>InvalidOperationException</c>, which is not a
    /// <c>JsonException</c>, so it escaped every handler's catch and became a 500 with
    /// "the interface could not complete that request" — a sentence that tells a developer
    /// nothing about what they sent. Well-formed JSON of the wrong shape is ordinary bad
    /// input, and every handler that reads a body now treats it that way.
    /// </remarks>
    [Theory]
    [InlineData("{\"case_id\":\"not a number\"}")]
    [InlineData("{\"case_id\":1,\"note\":{\"nested\":true}}")]
    [InlineData("{\"case_id\":[1,2]}")]
    public void APropertyOfTheWrongTypeIsABadRequest(string body)
    {
        var status = State(_root).Run.Start(body).Status;

        Assert.True(status is 400 or 404, $"expected a 400 or 404, got {status}.");
    }

    /// <summary>The same gap, on the endpoints that were already there.</summary>
    [Fact]
    public void TheOlderEndpointsAlsoRefuseTheWrongTypeCleanly()
    {
        var state = State(_root);

        Assert.Equal(400, state.Analyze.Run("{\"text\":{\"value\":\"a trace\"}}").Status);
        Assert.Equal(400, state.Brief.Compose("{\"text\":{\"value\":\"a trace\"}}").Status);
        Assert.Equal(400, state.Projects.Choose("{\"root\":42}").Status);
    }

    [Fact]
    public void ABodyOverTheCapIsRefused()
    {
        Assert.Equal(413, State(_root).Run.Start(null).Status);
    }

    /// <summary>A case from another project is absent, not forbidden.</summary>
    [Fact]
    public void ACaseThatIsNotInThisProjectIsNotFound()
    {
        RecordCase();

        using (var store = new CaseStore(StorePath))
        {
            store.Runs.SaveProfile(_root, new AgentProfile
            {
                Label = "Test agent",
                Command = "definitely-not-a-real-command-4f2a",
            }, Now);
        }

        var response = State(_root).Run.Start("{\"case_id\":99999}");

        Assert.Equal(404, response.Status);
    }

    /// <summary>
    /// A configured agent that cannot be started is a 502, and the run is recorded.
    /// </summary>
    /// <remarks>
    /// The commonest real case — the agent was uninstalled since it was configured — and
    /// the reason the row is written <i>before</i> the process starts. A run recorded only
    /// on completion would have nothing to show for this, which is exactly the case a
    /// developer wants explained.
    /// </remarks>
    [Fact]
    public void AnAgentThatCannotStartIsRecordedAsFailedToStart()
    {
        var caseId = RecordCase();

        using (var store = new CaseStore(StorePath))
        {
            store.Runs.SaveProfile(_root, new AgentProfile
            {
                Label = "Ghost",
                Command = "definitely-not-a-real-command-4f2a",
            }, Now);
        }

        var response = State(_root).Run.Start($"{{\"case_id\":{caseId}}}");

        Assert.Equal(502, response.Status);

        using var after = new CaseStore(StorePath);
        var runs = after.History.ListRunsForCase(_root, caseId);

        Assert.Single(runs);
        Assert.Equal(RunOutcome.FailedToStart, runs[0].Outcome);

        // The brief that would have been sent is still retrievable (FR-011).
        Assert.NotEmpty(runs[0].BriefText);
        Assert.Equal("Ghost", runs[0].AgentLabel);
    }

    [Fact]
    public void PollingARunThatDoesNotExistIsNotFound()
    {
        Assert.Equal(404, State(_root).Run.Poll("/api/run/4242", "0").Status);
    }

    [Fact]
    public void StoppingARunThatDoesNotExistIsNotFound()
    {
        Assert.Equal(404, State(_root).Run.Stop("/api/run/4242/stop").Status);
    }

    /// <summary>The agent surface answers null rather than an error when none is set.</summary>
    [Fact]
    public void TheAgentIsNullUntilOneIsConfigured()
    {
        var response = State(_root).Agent.Read();

        Assert.Equal(200, response.Status);
        Assert.Null(Body(response)["configured"]);
    }

    [Fact]
    public void AProfileNamingAMissingProgramIsRefusedWhenItIsSaved()
    {
        var response = State(_root).Agent.Save(
            "{\"label\":\"Ghost\",\"command\":\"definitely-not-a-real-command-4f2a\",\"args\":[]}");

        Assert.Equal(400, response.Status);
        Assert.Contains("no program named", Body(response)["error"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TwoPlaceholdersAreRefusedWhenTheProfileIsSaved()
    {
        // A command that certainly exists on any machine running these tests.
        var command = OperatingSystem.IsWindows() ? "cmd" : "sh";

        var response = State(_root).Agent.Save(
            $"{{\"label\":\"Two\",\"command\":\"{command}\",\"args\":[\"{{brief}}\",\"{{brief_path}}\"]}}");

        Assert.Equal(400, response.Status);
    }

    [Fact]
    public void RemovingTheAgentReturnsToTheSupportedNoAgentState()
    {
        using (var store = new CaseStore(StorePath))
        {
            store.RememberProject(new ProjectInfo { Root = _root, IsGitWorkingTree = false }, Now);

            store.Runs.SaveProfile(_root, new AgentProfile
            {
                Label = "Test agent",
                Command = OperatingSystem.IsWindows() ? "cmd" : "sh",
            }, Now);
        }

        var state = State(_root);

        Assert.Equal(204, state.Agent.Remove().Status);
        Assert.Null(Body(state.Agent.Read())["configured"]);
    }
}
