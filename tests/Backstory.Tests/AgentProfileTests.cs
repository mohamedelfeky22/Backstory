using System.Text;
using System.Text.Json.Nodes;
using Backstory.Agent;
using Backstory.Domain;
using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>
/// Choosing an agent, changing it, and working without one.
/// </summary>
/// <remarks>
/// Two things are asserted here that the product would otherwise only promise.
/// <list type="number">
/// <item><b>A profile is checked when it is saved</b>, not when the developer is trying to
/// fix a crash (FR-006). Every rule in <c>contracts/agent-profile.md</c> is refused in the
/// words that contract fixes.</item>
/// <item><b>No agent is a supported way to work</b> (AC-11), not a degraded one. Every
/// endpoint behaves, and the primary action copies the brief.</item>
/// </list>
/// </remarks>
public sealed class AgentProfileTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-profile-" + Guid.NewGuid().ToString("N"));

    private readonly string _root;

    /// <summary>A command that certainly exists wherever these tests run.</summary>
    private static string RealCommand => OperatingSystem.IsWindows() ? "powershell" : "/bin/sh";

    public AgentProfileTests()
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

    private UiState State() => new(StorePath, _root);

    private static JsonNode Body(HandlerResponse response) => JsonNode.Parse(response.Text)!;

    private static string Error(HandlerResponse response) => Body(response)["error"]!.GetValue<string>();

    // ---- validation, in the words the contract fixes -------------------------------

    [Fact]
    public void AProfileWithNoNameIsRefused()
    {
        var response = State().Agent.Save($"{{\"label\":\"\",\"command\":\"{RealCommand}\"}}");

        Assert.Equal(400, response.Status);
        Assert.Contains("name you will recognise", Error(response), StringComparison.Ordinal);
    }

    [Fact]
    public void ANameLongerThanTheLimitIsRefused()
    {
        var tooLong = new string('x', 41);
        var response = State().Agent.Save($"{{\"label\":\"{tooLong}\",\"command\":\"{RealCommand}\"}}");

        Assert.Equal(400, response.Status);
    }

    [Fact]
    public void AnUnresolvableCommandIsRefusedByName()
    {
        var response = State().Agent.Save(
            "{\"label\":\"Ghost\",\"command\":\"definitely-not-a-real-command-4f2a\"}");

        Assert.Equal(400, response.Status);
        Assert.Contains("definitely-not-a-real-command-4f2a", Error(response), StringComparison.Ordinal);
    }

    [Fact]
    public void AWorkingDirectoryThatDoesNotExistIsRefused()
    {
        var response = State().Agent.Save(
            $"{{\"label\":\"Elsewhere\",\"command\":\"{RealCommand}\",\"cwd\":\"C:\\\\nowhere-4f2a\"}}");

        Assert.Equal(400, response.Status);
        Assert.Contains("working directory", Error(response), StringComparison.Ordinal);
    }

    /// <summary>The project-root placeholder is resolved later, so it is not a missing folder.</summary>
    [Fact]
    public void TheProjectRootPlaceholderIsAcceptedAsAWorkingDirectory()
    {
        var response = State().Agent.Save(
            $"{{\"label\":\"Rooted\",\"command\":\"{RealCommand}\",\"cwd\":\"{{project_root}}\"}}");

        Assert.Equal(200, response.Status);
    }

    [Fact]
    public void MoreThanOnePlaceholderIsRefused()
    {
        var response = State().Agent.Save(
            $"{{\"label\":\"Two\",\"command\":\"{RealCommand}\",\"args\":[\"{{brief}}\",\"{{brief_path}}\"]}}");

        Assert.Equal(400, response.Status);
        Assert.Contains("once, not both", Error(response), StringComparison.Ordinal);
    }

    [Fact]
    public void AProfileWithNoProjectChosenIsRefused()
    {
        var state = new UiState(StorePath, currentProjectRoot: null);

        Assert.Equal(400, state.Agent.Save($"{{\"label\":\"X\",\"command\":\"{RealCommand}\"}}").Status);
        Assert.Equal(400, state.Agent.Read().Status);
        Assert.Equal(400, state.Agent.Remove().Status);
    }

    // ---- persistence ----------------------------------------------------------------

    /// <summary>A profile survives the window closing, because it belongs to the project.</summary>
    [Fact]
    public void AProfileIsRememberedAgainstItsProject()
    {
        var saved = State().Agent.Save(
            $"{{\"label\":\"Mine\",\"command\":\"{RealCommand}\",\"args\":[\"-NoProfile\"],\"stdin\":true}}");

        Assert.Equal(200, saved.Status);

        // A second interface over the same store — the same thing a restart is.
        var configured = Body(State().Agent.Read())["configured"]!;

        Assert.Equal("Mine", configured["label"]!.GetValue<string>());
        Assert.Equal(RealCommand, configured["command"]!.GetValue<string>());
        Assert.Equal("-NoProfile", configured["args"]!.AsArray()[0]!.GetValue<string>());
        Assert.True(configured["stdin"]!.GetValue<bool>());
    }

    /// <summary>
    /// The agent belongs to a project, not to the machine (FR-003).
    /// </summary>
    /// <remarks>
    /// The store spans every project a developer has used. A profile that leaked between
    /// them would run a client's configured agent against an open-source checkout, which
    /// is the same class of mistake the case-memory scoping exists to prevent.
    /// </remarks>
    [Fact]
    public void AProfileDoesNotLeakBetweenProjects()
    {
        var other = Path.Combine(_directory, "other");
        Directory.CreateDirectory(other);

        State().Agent.Save($"{{\"label\":\"Mine\",\"command\":\"{RealCommand}\"}}");

        var elsewhere = new UiState(StorePath, other);

        Assert.Null(Body(elsewhere.Agent.Read())["configured"]);
    }

    [Fact]
    public void ChangingTheAgentReplacesIt()
    {
        var state = State();

        state.Agent.Save($"{{\"label\":\"First\",\"command\":\"{RealCommand}\"}}");
        state.Agent.Save($"{{\"label\":\"Second\",\"command\":\"{RealCommand}\"}}");

        Assert.Equal("Second", Body(state.Agent.Read())["configured"]!["label"]!.GetValue<string>());
    }

    // ---- no agent, which is a supported way to work ---------------------------------

    /// <summary>
    /// With no agent configured, everything else behaves (AC-11).
    /// </summary>
    /// <remarks>
    /// Asserted endpoint by endpoint rather than as a claim, because "fully usable" is a
    /// release criterion and the ways it could quietly stop being true — an analysis that
    /// refuses, a brief that will not compose — are all silent.
    /// </remarks>
    [Fact]
    public void WithNoAgentTheRestOfTheProductStillWorks()
    {
        var state = State();

        Assert.Null(Body(state.Agent.Read())["configured"]);

        var trace = "System.NullReferenceException: boom\n"
            + "   at OrderService.Find(Int32 id) in "
            + Path.Combine(_root, "src", "OrderService.cs") + ":line 3\n";

        var analysis = state.Analyze.Run(
            System.Text.Json.JsonSerializer.Serialize(new { text = trace }));

        Assert.Equal(200, analysis.Status);

        // The primary action with no agent is Copy brief, and it must produce a real one.
        var brief = state.Brief.Compose(System.Text.Json.JsonSerializer.Serialize(new { text = trace }));

        Assert.Equal(200, brief.Status);
        Assert.Contains("Backstory brief", Body(brief)["markdown"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.Equal(200, state.Cases.List("10").Status);
    }

    /// <summary>Removing an agent returns to that state rather than breaking anything.</summary>
    [Fact]
    public void RemovingTheAgentIsSupportedAndRepeatable()
    {
        var state = State();

        state.Agent.Save($"{{\"label\":\"Mine\",\"command\":\"{RealCommand}\"}}");

        Assert.Equal(204, state.Agent.Remove().Status);
        Assert.Equal(204, state.Agent.Remove().Status);
        Assert.Null(Body(state.Agent.Read())["configured"]);
    }

    // ---- detection ------------------------------------------------------------------

    /// <summary>
    /// Detection reports; it never configures.
    /// </summary>
    /// <remarks>
    /// A profile Backstory chose is a profile the developer did not. The list is a
    /// convenience — Build Spec Section 15's preset question is still open — and being
    /// wrong about an entry must cost one configuration step, not the feature.
    /// </remarks>
    [Fact]
    public void DetectionNeverConfiguresAnything()
    {
        var read = Body(State().Agent.Read());

        Assert.Null(read["configured"]);
        Assert.NotNull(read["detected"]);
    }

    /// <summary>A detected entry carries enough to be used in one click.</summary>
    [Fact]
    public void ADetectedAgentCarriesItsPresetInvocation()
    {
        // Detection only reports what is installed, so this asserts the shape of a preset
        // rather than requiring any particular agent to be on the machine.
        var preset = AgentDetector.PresetFor("ollama");

        Assert.NotNull(preset);
        Assert.Equal("ollama", preset!.Command);
        Assert.NotEmpty(preset.Args);

        // "Local model support" is a command, not a client: the profile carries no
        // endpoint, and the brief goes to the program on standard input.
        Assert.True(preset.Stdin);
    }

    [Fact]
    public void AnUnknownCommandHasNoPreset()
    {
        Assert.Null(AgentDetector.PresetFor("definitely-not-a-real-command-4f2a"));
    }

    /// <summary>Resolution is a filesystem read, never an execution.</summary>
    /// <remarks>
    /// "Run it with --version to see if it is there" would be executing a command
    /// Backstory chose, which Principle VI does not permit.
    /// </remarks>
    [Fact]
    public void ResolvingACommandRunsNothing()
    {
        var detector = File.ReadAllText(Path.Combine(
            TestPaths.RepositoryRoot, "src", "Backstory.Agent", "AgentDetector.cs"));

        Assert.DoesNotContain("Process", detector, StringComparison.Ordinal);
        Assert.Null(AgentDetector.Resolve("definitely-not-a-real-command-4f2a"));
        Assert.Null(AgentDetector.Resolve(""));
    }

    // ---- the chooser on screen -------------------------------------------------------

    /// <summary>The question can be skipped, and skipping is offered on the first run.</summary>
    [Fact]
    public void TheChooserOffersSkipOnFirstRun()
    {
        var chooser = Encoding.UTF8.GetString(StaticAssets.Read("/render/agent.js")!);

        Assert.Contains("firstRun", chooser, StringComparison.Ordinal);
        Assert.Contains("Skip", chooser, StringComparison.Ordinal);

        // And it says what skipping means, rather than leaving it as a dead end.
        Assert.Contains("copies the brief", chooser, StringComparison.Ordinal);
    }

    /// <summary>The chooser renders captured text through the one module, like everything else.</summary>
    [Fact]
    public void TheChooserBuildsNodesThroughTheOneModule()
    {
        var chooser = Encoding.UTF8.GetString(StaticAssets.Read("/render/agent.js")!);

        Assert.Contains("from \"./text.js\"", chooser, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", chooser, StringComparison.Ordinal);
    }
}
