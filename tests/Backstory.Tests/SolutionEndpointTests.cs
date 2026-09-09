using System.Text.Json.Nodes;
using Backstory.Domain;
using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>
/// A real agent, a real repository, and the result a developer reads afterwards.
/// </summary>
/// <remarks>
/// The composer is tested from strings elsewhere. What this adds is the part no unit test
/// can reach: an agent process that genuinely edits a file on disk, and a diff that is
/// therefore <b>observed rather than claimed</b>. The agent here says it changed one file
/// and actually changes another — because an agent's account of its own edits can be wrong
/// without lying, and reading the working tree is what makes the diff true by construction.
/// </remarks>
public sealed class SolutionEndpointTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly GitRepositoryFixture _repo = new();
    private readonly string _storeDirectory = Path.Combine(
        Path.GetTempPath(), "backstory-sol-" + Guid.NewGuid().ToString("N"));

    public SolutionEndpointTests()
    {
        Directory.CreateDirectory(_storeDirectory);

        _repo.Write("src/OrderService.cs", "class OrderService\n{\n    string Find(int id) => null!;\n}\n");
        _repo.Commit("first");
    }

    public void Dispose()
    {
        _repo.Dispose();

        try
        {
            Directory.Delete(_storeDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
        }
    }

    private string StorePath => Path.Combine(_storeDirectory, "cases.db");

    /// <summary>
    /// An agent that edits one file, creates another, and misreports what it did.
    /// </summary>
    /// <remarks>
    /// The misreporting is the point. If the solution ever starts believing the output
    /// instead of the tree, this fixture is what notices.
    /// </remarks>
    private AgentProfile EditingAgent()
    {
        var edited = Path.Combine(_repo.Root, "src", "OrderService.cs").Replace("\\", "\\\\");
        var created = Path.Combine(_repo.Root, "src", "Added.cs").Replace("\\", "\\\\");

        return OperatingSystem.IsWindows()
            ? new AgentProfile
            {
                Label = "Editor",
                Command = "powershell",
                Args =
                [
                    "-NoProfile",
                    "-Command",
                    "Write-Output 'Reading src/OrderService.cs'; "
                    + $"Set-Content -NoNewline -Encoding utf8 '{edited}' \"class OrderService`n{{`n    string Find(int id) => string.Empty;`n}}`n\"; "
                    + $"Set-Content -NoNewline -Encoding utf8 '{created}' \"class Added {{ }}`n\"; "
                    + "Write-Output 'I also rewrote src/Nowhere.cs, which does not exist.'; "
                    + "Write-Output 'The Find method returned null unconditionally.'",
                ],
            }
            : new AgentProfile
            {
                Label = "Editor",
                Command = "/bin/sh",
                Args =
                [
                    "-c",
                    "echo 'Reading src/OrderService.cs'; "
                    + $"printf 'class OrderService\\n{{\\n    string Find(int id) => string.Empty;\\n}}\\n' > '{Path.Combine(_repo.Root, "src", "OrderService.cs")}'; "
                    + $"printf 'class Added {{ }}\\n' > '{Path.Combine(_repo.Root, "src", "Added.cs")}'; "
                    + "echo 'I also rewrote src/Nowhere.cs, which does not exist.'; "
                    + "echo 'The Find method returned null unconditionally.'",
                ],
            };
    }

    private long RecordCase()
    {
        using var store = new CaseStore(StorePath);

        return store.Record(new CaseRecord
        {
            ProjectRoot = _repo.Root,
            Signature = new ErrorSignature { Value = "sig-sol", Normalised = "boom" },
            Kind = CaptureKind.Exception,
            ErrorType = "System.NullReferenceException",
            RawInput = "System.NullReferenceException: boom\n"
                + "   at OrderService.Find(Int32 id) in "
                + Path.Combine(_repo.Root, "src", "OrderService.cs") + ":line 3\n",
            At = Now,
        })!.Value;
    }

    /// <summary>Runs the agent to completion and returns the solution document.</summary>
    private (UiState State, long RunId, JsonNode Solution) RunToCompletion()
    {
        Assert.True(_repo.GitAvailable, "git is not on PATH; the solution's diff comes from git.");

        var caseId = RecordCase();

        using (var store = new CaseStore(StorePath))
        {
            store.Runs.SaveProfile(_repo.Root, EditingAgent(), Now);
        }

        var state = new UiState(StorePath, _repo.Root);
        var started = state.Run.Start($"{{\"case_id\":{caseId}}}");

        Assert.Equal(200, started.Status);

        var runId = JsonNode.Parse(started.Text)!["run_id"]!.GetValue<long>();
        var run = state.Runs.ById(runId);

        Assert.NotNull(run);
        run!.Process.WaitForExit();

        var response = state.Run.Solution($"/api/run/{runId}/solution");

        Assert.Equal(200, response.Status);

        return (state, runId, JsonNode.Parse(response.Text)!);
    }

    [Fact]
    public void TheSolutionShowsTheFilesThatActuallyChanged()
    {
        var (state, _, solution) = RunToCompletion();

        using (state)
        {
            var files = solution["changed_files"]!.AsArray()
                .Select(f => f!["path"]!.GetValue<string>())
                .ToList();

            Assert.Contains(files, p => p.EndsWith("OrderService.cs", StringComparison.Ordinal));
            Assert.Contains(files, p => p.EndsWith("Added.cs", StringComparison.Ordinal));

            // The agent said it rewrote a file that does not exist. The tree is what is
            // reported, so its claim changes nothing.
            Assert.DoesNotContain(files, p => p.Contains("Nowhere", StringComparison.Ordinal));
        }
    }

    /// <summary>A created file is shown as new, which `git diff` alone could not see.</summary>
    [Fact]
    public void ACreatedFileAppearsAsNew()
    {
        var (state, _, solution) = RunToCompletion();

        using (state)
        {
            var created = solution["changed_files"]!.AsArray()
                .Single(f => f!["path"]!.GetValue<string>().EndsWith("Added.cs", StringComparison.Ordinal))!;

            Assert.True(created["is_new"]!.GetValue<bool>());
        }
    }

    /// <summary>An edited file carries a real diff, read from the working tree.</summary>
    [Fact]
    public void AnEditedFileCarriesItsDiff()
    {
        var (state, _, solution) = RunToCompletion();

        using (state)
        {
            var edited = solution["changed_files"]!.AsArray()
                .Single(f => f!["path"]!.GetValue<string>().EndsWith("OrderService.cs", StringComparison.Ordinal))!;

            Assert.False(edited["is_new"]!.GetValue<bool>());

            var diff = edited["diff"]!.GetValue<string>();

            Assert.Contains("string.Empty", diff, StringComparison.Ordinal);
            Assert.Contains("null!", diff, StringComparison.Ordinal);
            Assert.True(edited["lines_added"]!.GetValue<int>() > 0);
        }
    }

    [Fact]
    public void TheExplanationIsTheAgentsClosingWords()
    {
        var (state, _, solution) = RunToCompletion();

        using (state)
        {
            Assert.Contains(
                "returned null unconditionally",
                solution["explanation"]!.GetValue<string>(),
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheSummaryNamesTheErrorAndTheCount()
    {
        var (state, _, solution) = RunToCompletion();

        using (state)
        {
            var summary = solution["summary"]!.GetValue<string>();

            Assert.Contains("System.NullReferenceException", summary, StringComparison.Ordinal);
            Assert.Contains("Editor", summary, StringComparison.Ordinal);
            Assert.Contains("2 files changed", summary, StringComparison.Ordinal);
        }
    }

    /// <summary>The run is recorded with what it left behind (FR-030).</summary>
    [Fact]
    public void TheRunRecordCarriesTheDiffAndTheExplanation()
    {
        var (state, runId, solution) = RunToCompletion();
        long caseId;

        using (state)
        {
            caseId = solution["case_id"]!.GetValue<long>();
            Assert.Equal(runId, solution["run"]!["id"]!.GetValue<long>());
        }

        using var store = new CaseStore(StorePath);
        var run = Assert.Single(store.History.ListRunsForCase(_repo.Root, caseId));

        Assert.Equal(RunOutcome.Completed, run.Outcome);
        Assert.Equal(0, run.ExitCode);
        Assert.NotNull(run.DiffText);
        Assert.NotNull(run.ExplanationText);

        // What was sent stays retrievable for the life of the case (FR-011).
        Assert.NotEmpty(run.BriefText);
    }

    /// <summary>
    /// The brief reaches the agent as a file too, and as a path in the environment.
    /// </summary>
    /// <remarks>
    /// This was the one gap Week 4 shipped around for a while: the interface could not write
    /// a file, so a <c>{brief_path}</c> profile had nothing to point at. Both forms now work,
    /// and the environment variable carries the <b>path</b> — never the brief's text, which
    /// every grandchild process would inherit.
    /// </remarks>
    [Fact]
    public void TheBriefIsWrittenToDiskAndFoundBothWays()
    {
        var caseId = RecordCase();
        var report = Path.Combine(_storeDirectory, "seen.txt");
        var script = Path.Combine(_storeDirectory, OperatingSystem.IsWindows() ? "reader.ps1" : "reader.sh");

        // An agent that reads the brief from the path it was given, and reports what the
        // environment told it. A script file rather than an inline command, because
        // `powershell -Command` does not populate $args.
        File.WriteAllText(script, OperatingSystem.IsWindows()
            ? "param($given)\n"
              + $"Set-Content -Encoding utf8 '{report}' @(\"ARG $given\", \"ENV $env:BACKSTORY_BRIEF\", "
              + "\"FIRSTLINE $(Get-Content $given -TotalCount 1)\")\n"
            : "#!/bin/sh\n"
              + $"{{ echo \"ARG $1\"; echo \"ENV $BACKSTORY_BRIEF\"; echo \"FIRSTLINE $(head -n 1 \"$1\")\"; }} > '{report}'\n");

        using (var store = new CaseStore(StorePath))
        {
            store.Runs.SaveProfile(_repo.Root, OperatingSystem.IsWindows()
                ? new AgentProfile
                {
                    Label = "Reader",
                    Command = "powershell",
                    Args = ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "{brief_path}"],
                }
                : new AgentProfile
                {
                    Label = "Reader",
                    Command = "/bin/sh",
                    Args = [script, "{brief_path}"],
                }, Now);
        }

        using var state = new UiState(StorePath, _repo.Root);
        var started = state.Run.Start($"{{\"case_id\":{caseId}}}");

        Assert.Equal(200, started.Status);

        var runId = JsonNode.Parse(started.Text)!["run_id"]!.GetValue<long>();
        state.Runs.ById(runId)!.Process.WaitForExit();

        var expected = Path.Combine(_repo.Root, ".backstory", "briefs", caseId + ".md");

        Assert.True(File.Exists(expected), "the brief was not written where Section 6.2 says it goes.");

        var seen = File.ReadAllText(report);

        // The argument was substituted with the real path...
        Assert.Contains("ARG " + expected, seen, StringComparison.OrdinalIgnoreCase);

        // ...the environment carries the same path, unasked...
        Assert.Contains("ENV " + expected, seen, StringComparison.OrdinalIgnoreCase);

        // ...and the file at that path is the brief.
        Assert.Contains("FIRSTLINE # Backstory brief", seen, StringComparison.Ordinal);

        // The brief on disk is the brief that was recorded as sent.
        using var store2 = new CaseStore(StorePath);
        var run = Assert.Single(store2.History.ListRunsForCase(_repo.Root, caseId));

        Assert.Equal(File.ReadAllText(expected), run.BriefText);
    }

    /// <summary>Asking for a result before there is one is a 409, not an empty document.</summary>
    [Fact]
    public void TheSolutionIsRefusedWhileTheRunIsStillGoing()
    {
        var caseId = RecordCase();

        using (var store = new CaseStore(StorePath))
        {
            store.Runs.SaveProfile(_repo.Root, new AgentProfile
            {
                Label = "Sleeper",
                Command = OperatingSystem.IsWindows() ? "powershell" : "/bin/sh",
                Args = OperatingSystem.IsWindows()
                    ? ["-NoProfile", "-Command", "Start-Sleep -Seconds 60"]
                    : ["-c", "sleep 60"],
            }, Now);
        }

        using var state = new UiState(StorePath, _repo.Root);
        var started = state.Run.Start($"{{\"case_id\":{caseId}}}");

        Assert.Equal(200, started.Status);

        var runId = JsonNode.Parse(started.Text)!["run_id"]!.GetValue<long>();

        Assert.Equal(409, state.Run.Solution($"/api/run/{runId}/solution").Status);
    }

    [Fact]
    public void ASolutionForARunThatDoesNotExistIsNotFound()
    {
        using var state = new UiState(StorePath, _repo.Root);

        Assert.Equal(404, state.Run.Solution("/api/run/4242/solution").Status);
    }

    /// <summary>Marking solved is the developer's verdict, and it is idempotent.</summary>
    [Fact]
    public void ACaseCanBeMarkedSolvedAndSayingItTwiceIsFine()
    {
        var caseId = RecordCase();

        using var state = new UiState(StorePath, _repo.Root);

        Assert.Equal(200, state.Solve.Solve($"/api/cases/{caseId}/solved").Status);
        Assert.Equal(200, state.Solve.Solve($"/api/cases/{caseId}/solved").Status);

        using var store = new CaseStore(StorePath);
        var recent = store.History.ListRecentCases(_repo.Root, 10);

        Assert.Equal(CaseStatus.Solved, Assert.Single(recent).Status);
    }

    /// <summary>A case from another project cannot be marked solved through this one.</summary>
    [Fact]
    public void ACaseFromAnotherProjectCannotBeSolved()
    {
        RecordCase();

        using var state = new UiState(StorePath, _repo.Root);

        Assert.Equal(404, state.Solve.Solve("/api/cases/99999/solved").Status);
    }

    /// <summary>A follow-up with nothing to say is refused before anything is sent.</summary>
    [Fact]
    public void AFollowUpNeedsSomethingToSay()
    {
        var (state, runId, _) = RunToCompletion();

        using (state)
        {
            Assert.Equal(400, state.Run.FollowUp($"/api/run/{runId}/follow-up", "{\"note\":\"   \"}").Status);
            Assert.Equal(400, state.Run.FollowUp($"/api/run/{runId}/follow-up", "{}").Status);
        }
    }

    /// <summary>
    /// A follow-up is a new run, and the previous record is untouched.
    /// </summary>
    /// <remarks>
    /// Two runs, two rows, two honest accounts of what was sent. Backstory holds no
    /// conversation state, so the note travels in the next brief rather than into a
    /// session that does not exist.
    /// </remarks>
    [Fact]
    public void AFollowUpStartsANewRunAndCarriesTheNote()
    {
        var (state, runId, solution) = RunToCompletion();
        long caseId;

        using (state)
        {
            caseId = solution["case_id"]!.GetValue<long>();

            var response = state.Run.FollowUp(
                $"/api/run/{runId}/follow-up",
                "{\"note\":\"It still throws on an empty order.\"}");

            Assert.Equal(200, response.Status);

            var second = JsonNode.Parse(response.Text)!["run_id"]!.GetValue<long>();
            Assert.NotEqual(runId, second);

            state.Runs.ById(second)?.Process.WaitForExit();
        }

        using var store = new CaseStore(StorePath);
        var runs = store.History.ListRunsForCase(_repo.Root, caseId);

        Assert.Equal(2, runs.Count);

        // The note reached the agent, inside the untrusted-content boundary.
        Assert.Contains("It still throws on an empty order.", runs[1].BriefText, StringComparison.Ordinal);
        Assert.Contains("UNTRUSTED CAPTURED OUTPUT", runs[1].BriefText, StringComparison.Ordinal);

        // The first run's record says exactly what it said before.
        Assert.DoesNotContain("It still throws", runs[0].BriefText, StringComparison.Ordinal);
    }
}
