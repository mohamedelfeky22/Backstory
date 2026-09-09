using Backstory.Agent;
using Backstory.Domain;
using Backstory.Git;

namespace Backstory.Ui;

/// <summary>One agent run, alive for as long as the interface is.</summary>
public sealed class LiveRun
{
    public required long RunId { get; init; }

    public required long CaseId { get; init; }

    public required string AgentLabel { get; init; }

    public required AgentProcess Process { get; init; }

    /// <summary>The working tree as it was before the agent touched anything.</summary>
    public required WorkingTreeSnapshot Before { get; init; }

    public required string ProjectRoot { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>What was shown to the developer before anything was sent.</summary>
    public required int EstimatedTokens { get; init; }

    public required int RedactionCount { get; init; }

    /// <summary>
    /// The error this case is about, for the summary line.
    /// </summary>
    /// <remarks>
    /// Carried from the analysis rather than read back from the agent's output, because
    /// the summary is composed from facts Backstory holds — never from the agent's prose.
    /// </remarks>
    public string? ErrorType { get; init; }

    /// <summary>Set when the developer pressed Stop, so the ending can be named correctly.</summary>
    public bool WasStopped { get; set; }

    /// <summary>Whether this run has already been written back to the store.</summary>
    public bool Recorded { get; set; }

    /// <summary>
    /// The result, composed once when the run ended.
    /// </summary>
    /// <remarks>
    /// Composed at completion rather than on request because it needs the working tree as
    /// it was <i>before</i> the agent touched it, and that snapshot exists only here. The
    /// document itself is derived and never stored — what the store keeps is the record of
    /// what was sent and what came back.
    /// </remarks>
    public SolutionDocument? Solution { get; set; }
}

/// <summary>The runs this interface is looking after.</summary>
/// <remarks>
/// Held in memory and nowhere else. A row in a database claiming a process is running is
/// a lie the moment the host exits, and this host is designed to exit — so what the store
/// records is what a run <i>was</i>, and what lives here is what a run <i>is</i>.
/// <para>
/// <b>One live run per case (FR-021).</b> Two agents editing one working tree is a class
/// of bug this product exists to avoid creating, so a second start is refused with a
/// reason rather than queued. A queue would mean a developer walking away from a screen
/// that was still going to start a process, which is Principle IV wearing a different hat.
/// </para>
/// <para>
/// <b>Disposing kills everything.</b> That is not tidiness, it is FR-020: closing the
/// interface ends every process it started. A run does not extend the host's life, and
/// the poll that watches a run is also the heartbeat that keeps the host alive — so a
/// developer who closes the tab stops both at once.
/// </para>
/// </remarks>
public sealed class RunSession : IDisposable
{
    private readonly Dictionary<long, LiveRun> _live = [];
    private readonly Lock _gate = new();

    /// <summary>
    /// The <b>still running</b> run for a case, if there is one.
    /// </summary>
    /// <remarks>
    /// A run that has ended is kept so it can still be polled and read, but it does not
    /// block a new one. FR-021 forbids two agents in one working tree at the same time;
    /// it does not forbid running the agent again — and a follow-up is by definition a
    /// second run for the same case.
    /// </remarks>
    public LiveRun? ForCase(long caseId)
    {
        lock (_gate)
        {
            var run = _live.GetValueOrDefault(caseId);
            return run is not null && !run.Process.HasExited ? run : null;
        }
    }

    /// <summary>A run by its id, live or just-ended-but-not-yet-collected.</summary>
    public LiveRun? ById(long runId)
    {
        lock (_gate)
        {
            return _live.Values.FirstOrDefault(r => r.RunId == runId);
        }
    }

    /// <summary>Registers a started run. False when one is already live for that case.</summary>
    /// <remarks>
    /// A finished run for the same case is replaced, and its process and job handle are
    /// released as it goes. Without that the session would grow a dead entry per run and
    /// hold the handles for the life of the window — which is the "no lingering handles"
    /// half of FR-020, and the half that leaks quietly rather than failing.
    /// </remarks>
    public bool TryAdd(LiveRun run)
    {
        lock (_gate)
        {
            if (_live.TryGetValue(run.CaseId, out var existing))
            {
                if (!existing.Process.HasExited)
                {
                    return false;
                }

                existing.Process.Dispose();
            }

            _live[run.CaseId] = run;
            return true;
        }
    }

    /// <summary>Forgets a run once it has ended and been recorded.</summary>
    public void Remove(long runId)
    {
        lock (_gate)
        {
            var found = _live.FirstOrDefault(pair => pair.Value.RunId == runId);

            if (found.Value is not null)
            {
                found.Value.Process.Dispose();
                _live.Remove(found.Key);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var run in _live.Values)
            {
                run.WasStopped = true;
                run.Process.Dispose();
            }

            _live.Clear();
        }
    }
}
