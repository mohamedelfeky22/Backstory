using System.Text;
using System.Text.Json.Nodes;
using Backstory.Agent;
using Backstory.Domain;
using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>
/// The requirements the release gate does not reach.
/// </summary>
/// <remarks>
/// AC-1 through AC-15 all passed while several requirements and one constitution MUST were
/// unmet, because acceptance criteria sample the product and requirements describe it. These
/// are the gaps a convergence pass found, each pinned so it cannot reopen.
/// </remarks>
public sealed class ConvergenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-conv-" + Guid.NewGuid().ToString("N"));

    private readonly string _root;

    public ConvergenceTests()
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

    // ---- T095: the click-through record (Constitution VII, FR-011, FR-012) -------------

    /// <summary>
    /// Exactly what was sent is retrievable, byte for byte.
    /// </summary>
    /// <remarks>
    /// Principle VII: "The privacy state MUST be visible at all times, with a click-through
    /// record of exactly what was sent once a brief leaves the machine." The store had kept
    /// <c>brief_text</c> since Week 2 and nothing could reach it — the principle was
    /// satisfied in the database and not in the product.
    /// <para>
    /// Byte for byte matters: a screen that <i>recomposed</i> the brief could differ from
    /// what actually left, which is the one thing this record must never do.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheBriefThatWasSentIsRetrievableByteForByte()
    {
        const string sent = "# Backstory brief\n\nEverything inside a block labelled UNTRUSTED…\n";

        var caseId = RecordCase();
        long runId;

        using (var store = new CaseStore(StorePath))
        {
            runId = store.Runs.Start(caseId, "Claude Code", sent, 2606, 3, Now)!.Value;
        }

        var response = new UiState(StorePath, _root).Run.Sent($"/api/run/{runId}/sent");

        Assert.Equal(200, response.Status);

        var body = JsonNode.Parse(response.Text)!;

        Assert.Equal(sent, body["markdown"]!.GetValue<string>());
        Assert.Equal("Claude Code", body["agent_label"]!.GetValue<string>());
        Assert.Equal(2606, body["estimated_tokens"]!.GetValue<int>());
        Assert.Equal(3, body["redaction_count"]!.GetValue<int>());
    }

    /// <summary>The record outlives the run, the window and the host.</summary>
    /// <remarks>
    /// Read from the store rather than from the live session, which is what makes "for the
    /// life of the case" (FR-011) true rather than "for as long as the tab is open".
    /// </remarks>
    [Fact]
    public void TheRecordSurvivesTheSessionThatMadeIt()
    {
        var caseId = RecordCase();
        long runId;

        using (var store = new CaseStore(StorePath))
        {
            runId = store.Runs.Start(caseId, "Claude Code", "the brief", 10, 0, Now)!.Value;
            store.Runs.Complete(runId, RunOutcome.Completed, 0, "out", null, null, Now.AddMinutes(1));
        }

        // A second interface over the same store — the same thing a restart is. The run is
        // not in its session at all.
        var state = new UiState(StorePath, _root);

        Assert.Null(state.Runs.ById(runId));
        Assert.Equal(200, state.Run.Sent($"/api/run/{runId}/sent").Status);
    }

    /// <summary>A run from another project is absent, not refused.</summary>
    [Fact]
    public void TheRecordIsScopedToItsProject()
    {
        var caseId = RecordCase();
        long runId;

        using (var store = new CaseStore(StorePath))
        {
            runId = store.Runs.Start(caseId, "Claude Code", "the brief", 10, 0, Now)!.Value;
        }

        var other = Path.Combine(_directory, "other");
        Directory.CreateDirectory(other);

        Assert.Equal(404, new UiState(StorePath, other).Run.Sent($"/api/run/{runId}/sent").Status);
    }

    [Fact]
    public void TheIndicatorItselfOffersTheRecord()
    {
        var run = Encoding.UTF8.GetString(StaticAssets.Read("/run.js")!);

        // The visible half is not enough on its own: the principle asks for a click-through.
        Assert.Contains("privacy-clickable", run, StringComparison.Ordinal);
        Assert.Contains("showWhatWasSent", run, StringComparison.Ordinal);
        Assert.Contains("/sent", run, StringComparison.Ordinal);
    }

    // ---- T096: terminal control sequences (FR-016, US1/AC5) ---------------------------

    /// <summary>
    /// Agent colour codes never reach the screen.
    /// </summary>
    /// <remarks>
    /// Stripped on the way in, so nothing downstream — panel, raw toggle, explanation, run
    /// record — has ever seen an escape byte. Interpreting them in a browser is the
    /// vulnerability class this avoids rather than guards against.
    /// </remarks>
    [Theory]
    [InlineData("[31mred[0m", "red")]
    [InlineData("[1;32mPASSED[0m tests", "PASSED tests")]
    [InlineData("plain", "plain")]
    [InlineData("]0;a window titleafter", "after")]
    [InlineData("[2J[Hcleared", "cleared")]
    public void ControlSequencesAreStripped(string raw, string expected)
    {
        Assert.Equal(expected, new ControlSequenceFilter().Filter(raw));
    }

    /// <summary>
    /// A sequence split across two reads is still removed.
    /// </summary>
    /// <remarks>
    /// The case a stateless per-chunk strip gets wrong: output arrives in whatever chunks
    /// the pipe delivers, and a 4 KB boundary lands inside an escape often enough to matter.
    /// The leaked tail would be a character a developer sees once a week and can never
    /// reproduce.
    /// </remarks>
    [Fact]
    public void ASequenceSplitAcrossChunksIsStillRemoved()
    {
        var filter = new ControlSequenceFilter();

        var first = filter.Filter("before[3");
        var second = filter.Filter("1mafter");

        Assert.Equal("before", first);
        Assert.Equal("after", second);
    }

    [Fact]
    public void NewlinesAndTabsSurvive()
    {
        Assert.Equal("a\nb\tc", new ControlSequenceFilter().Filter("a\nb\tc"));
    }

    /// <summary>A carriage return is a spinner rewriting itself, not content.</summary>
    [Fact]
    public void CarriageReturnsAreDropped()
    {
        Assert.Equal("50%100%", new ControlSequenceFilter().Filter("50%\r100%"));
    }

    [Fact]
    public void TheAgentProcessFiltersWhatItStores()
    {
        var agent = File.ReadAllText(Path.Combine(
            TestPaths.RepositoryRoot, "src", "Backstory.Agent", "AgentProcess.cs"));

        Assert.Contains("ControlSequenceFilter", agent, StringComparison.Ordinal);
        Assert.Contains("filter.Filter(", agent, StringComparison.Ordinal);
    }

    // ---- T097: the brief stays copyable (FR-013) --------------------------------------

    /// <summary>
    /// Copy brief is reachable whether or not an agent is configured.
    /// </summary>
    /// <remarks>
    /// FR-013 says <i>whether or not</i>. With an agent configured the pinned action sends,
    /// so a developer who wants to hand the same brief to something else should not have to
    /// remove their agent to do it.
    /// </remarks>
    [Fact]
    public void TheBriefIsCopyableWithAnAgentConfiguredToo()
    {
        var shell = Encoding.UTF8.GetString(StaticAssets.Read("/")!);
        var app = Encoding.UTF8.GetString(StaticAssets.Read("/app.js")!);

        Assert.Contains("id=\"copy-also\"", shell, StringComparison.Ordinal);

        // Shown exactly when the primary action is not already Copy brief.
        Assert.Contains("copyAlso.hidden = !state.agent", app, StringComparison.Ordinal);
        Assert.Contains("copyAlso.addEventListener", app, StringComparison.Ordinal);
    }

    // ---- T098: open at the changed line (US2/AC4) -------------------------------------

    [Fact]
    public void TheEditorOpensAtTheChangedLineRatherThanTheTop()
    {
        var solution = Encoding.UTF8.GetString(StaticAssets.Read("/solution.js")!);

        Assert.Contains("firstChangedLine", solution, StringComparison.Ordinal);
        Assert.DoesNotContain("openInEditor(file.absolute_path, 1)", solution, StringComparison.Ordinal);

        // The hunk header is where the answer already was.
        Assert.Contains("@@ -", solution, StringComparison.Ordinal);
    }

    // ---- T099: waiting is distinguishable from working --------------------------------

    [Fact]
    public void AQuietRunSaysHowLongItHasBeenQuiet()
    {
        var run = Encoding.UTF8.GetString(StaticAssets.Read("/run.js")!);

        Assert.Contains("QUIET_MILLISECONDS", run, StringComparison.Ordinal);
        Assert.Contains("lastChangeAt", run, StringComparison.Ordinal);

        // And it does not claim to know which: Backstory cannot tell thinking from waiting,
        // and saying so is the honest answer.
        Assert.Contains("cannot tell", run, StringComparison.Ordinal);
    }

    private long RecordCase()
    {
        using var store = new CaseStore(StorePath);

        return store.Record(new CaseRecord
        {
            ProjectRoot = _root,
            Signature = new ErrorSignature { Value = "sig-conv", Normalised = "boom" },
            Kind = CaptureKind.Exception,
            ErrorType = "System.NullReferenceException",
            RawInput = "System.NullReferenceException: boom\n",
            At = Now,
        })!.Value;
    }
}
