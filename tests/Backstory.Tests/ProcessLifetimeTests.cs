using System.Diagnostics;
using Backstory.Agent;
using Backstory.Domain;
using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>
/// A stopped run is gone, and so is everything it started.
/// </summary>
/// <remarks>
/// AC-10 is the criterion this whole week is conditional on: a subprocess with permission
/// to edit source that cannot be stopped is not a feature. It gives one second for the
/// agent process <b>and its tree</b>, and agents start things — a test run, a language
/// server, a package manager.
/// <para>
/// These tests start a real child that starts a real grandchild, because that is the case
/// a naive parent-only kill passes in review and fails on a developer's machine. The
/// grandchild announces its own process id on stdout, so the assertion is about a process
/// that genuinely exists rather than about a mock.
/// </para>
/// </remarks>
public sealed class ProcessLifetimeTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-life-" + Guid.NewGuid().ToString("N"));

    private readonly string _root;

    public ProcessLifetimeTests()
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

    /// <summary>
    /// A command that starts a grandchild, prints its id, and then waits a long time.
    /// </summary>
    /// <remarks>
    /// Both processes outlive the test by a minute if nothing kills them, so a leak here
    /// is visible rather than racing the test runner's own teardown.
    /// </remarks>
    private static AgentProfile SleeperThatStartsASleeper() => OperatingSystem.IsWindows()
        ? new AgentProfile
        {
            Label = "Sleeper",
            Command = "powershell",
            Args =
            [
                "-NoProfile",
                "-Command",
                "$c = Start-Process -FilePath powershell -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 120' -PassThru; "
                + "Write-Output \"GRANDCHILD $($c.Id)\"; Start-Sleep -Seconds 120",
            ],
        }
        : new AgentProfile
        {
            Label = "Sleeper",
            Command = "/bin/sh",
            Args = ["-c", "sleep 120 & echo GRANDCHILD $!; sleep 120"],
        };

    private long RecordCase()
    {
        using var store = new CaseStore(StorePath);

        var id = store.Record(new CaseRecord
        {
            ProjectRoot = _root,
            Signature = new ErrorSignature { Value = "sig-life", Normalised = "boom" },
            Kind = CaptureKind.Exception,
            ErrorType = "System.NullReferenceException",
            RawInput = "System.NullReferenceException: boom\n"
                + "   at OrderService.Find(Int32 id) in " + Path.Combine(_root, "src", "OrderService.cs") + ":line 3\n",
            At = Now,
        });

        return id!.Value;
    }

    private (UiState State, long RunId, int GrandchildId) StartSleeper()
    {
        var caseId = RecordCase();

        using (var store = new CaseStore(StorePath))
        {
            store.Runs.SaveProfile(_root, SleeperThatStartsASleeper(), Now);
        }

        var state = new UiState(StorePath, _root);
        var response = state.Run.Start($"{{\"case_id\":{caseId}}}");

        Assert.Equal(200, response.Status);

        var run = state.Runs.ForCase(caseId);
        Assert.NotNull(run);

        // Wait for the grandchild to announce itself. The whole point of this fixture is
        // that a second process really exists before anything is stopped.
        var grandchild = 0;
        var deadline = DateTime.UtcNow.AddSeconds(20);

        while (DateTime.UtcNow < deadline && grandchild == 0)
        {
            var text = run!.Process.Output.Snapshot();
            var marker = text.IndexOf("GRANDCHILD ", StringComparison.Ordinal);

            if (marker >= 0)
            {
                var digits = new string(text[(marker + 11)..].TakeWhile(char.IsDigit).ToArray());

                if (digits.Length > 0 && text.IndexOf('\n', marker) > 0)
                {
                    grandchild = int.Parse(digits);
                }
            }

            if (grandchild == 0)
            {
                Thread.Sleep(50);
            }
        }

        Assert.True(grandchild != 0, "the fixture never reported a grandchild process id.");
        Assert.True(IsAlive(grandchild), "the grandchild was not running before the stop.");

        return (state, run!.RunId, grandchild);
    }

    private static bool IsAlive(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void AssertGoneWithin(int processId, TimeSpan bound, string what)
    {
        var clock = Stopwatch.StartNew();

        while (clock.Elapsed < bound && IsAlive(processId))
        {
            Thread.Sleep(10);
        }

        Assert.False(IsAlive(processId),
            $"{what} was still running {bound.TotalSeconds} seconds after the stop. " +
            "AC-10 gives one second for the agent and everything it started.");
    }

    /// <summary>Stop ends the agent and its tree inside AC-10's one second.</summary>
    [Fact]
    public void StoppingARunEndsTheWholeTreeWithinOneSecond()
    {
        var (state, runId, grandchild) = StartSleeper();

        using (state)
        {
            var clock = Stopwatch.StartNew();
            var response = state.Run.Stop($"/api/run/{runId}/stop");
            clock.Stop();

            Assert.Equal(204, response.Status);

            // The endpoint answers after the tree is gone rather than after the signal is
            // sent, so the caller's own elapsed time is the measurement AC-10 asks for.
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1),
                $"the stop took {clock.ElapsedMilliseconds} ms. AC-10 allows one second.");

            var run = state.Runs.ById(runId);
            Assert.NotNull(run);
            Assert.True(run!.Process.HasExited, "the agent process survived its own stop.");

            AssertGoneWithin(grandchild, TimeSpan.FromSeconds(1), "the grandchild process");
        }
    }

    /// <summary>A stopped run is recorded as stopped, not as a failure.</summary>
    /// <remarks>
    /// Four endings, and only one has an exit code. A developer who pressed Stop must not
    /// come back to a screen calling it a failure, and partial work must not be presented
    /// as a result.
    /// </remarks>
    [Fact]
    public void AStoppedRunIsRecordedAsStopped()
    {
        var (state, runId, _) = StartSleeper();
        long caseId;

        using (state)
        {
            caseId = state.Runs.ById(runId)!.CaseId;
            state.Run.Stop($"/api/run/{runId}/stop");
        }

        using var store = new CaseStore(StorePath);
        var runs = store.History.ListRunsForCase(_root, caseId);

        Assert.Single(runs);
        Assert.Equal(RunOutcome.Stopped, runs[0].Outcome);
        Assert.NotNull(runs[0].EndedAt);
    }

    /// <summary>
    /// Closing the interface leaves nothing running (FR-020, SC-004).
    /// </summary>
    /// <remarks>
    /// This is the case the job object exists for. <c>Process.Kill(entireProcessTree)</c>
    /// walks children from the parent, so it needs the parent alive and needs to get there
    /// first; a kill-on-close job needs neither. Here the graceful path is exercised —
    /// disposing the state, which is what <c>ServeCommand</c> does on every exit path —
    /// and the tree must be gone when it returns.
    /// </remarks>
    [Fact]
    public void ClosingTheInterfaceLeavesNoProcessRunning()
    {
        var (state, runId, grandchild) = StartSleeper();
        var run = state.Runs.ById(runId);

        Assert.NotNull(run);
        Assert.False(run!.Process.HasExited);

        var clock = Stopwatch.StartNew();
        state.Dispose();
        clock.Stop();

        Assert.True(run.Process.HasExited, "the agent survived the interface closing.");
        AssertGoneWithin(grandchild, TimeSpan.FromSeconds(1), "the grandchild process");

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2),
            $"closing took {clock.ElapsedMilliseconds} ms; nothing here should wait on the agent.");
    }

    /// <summary>
    /// The tree is held by a real job object, not only by a hopeful kill.
    /// </summary>
    /// <remarks>
    /// The distinction matters because the two differ exactly when it counts: if Backstory
    /// is killed rather than closed, there is nobody left to walk the tree, and only the
    /// job object still terminates it. Windows-only, and R3 records that as a platform gap
    /// rather than a solved problem.
    /// </remarks>
    [Fact]
    public void OnWindowsTheTreeIsHeldByAJobObject()
    {
        Assert.True(OperatingSystem.IsWindows(),
            "Week 4 targets win-x64. On another platform the process-group fallback applies "
            + "and this guarantee is weaker — see research R3.");

        var (state, runId, _) = StartSleeper();

        using (state)
        {
            var run = state.Runs.ById(runId);

            Assert.NotNull(run);
            Assert.True(run!.Process.KillIsGuaranteed,
                "the run is not inside a job object, so an orphan would survive Backstory being killed.");
        }
    }

    /// <summary>A case can be run again once its previous run has ended.</summary>
    /// <remarks>
    /// FR-021 forbids two agents in one working tree at the same time; it does not forbid
    /// running the agent again, and a follow-up is by definition a second run for the same
    /// case. The session therefore blocks on a <i>live</i> run only, and releases the
    /// finished one's process and job handle as it goes.
    /// </remarks>
    [Fact]
    public void AFinishedRunDoesNotBlockTheNextOne()
    {
        var (state, runId, _) = StartSleeper();

        using (state)
        {
            state.Run.Stop($"/api/run/{runId}/stop");

            var run = state.Runs.ById(runId);
            Assert.NotNull(run);
            Assert.True(run!.Process.HasExited);

            // The run has ended, so the case is free again.
            Assert.Null(state.Runs.ForCase(run.CaseId));
        }
    }
}
