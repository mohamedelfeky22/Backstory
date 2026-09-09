using Backstory.Ui.Handlers;

namespace Backstory.Ui;

/// <summary>What one run of the interface knows.</summary>
/// <remarks>
/// Three things, all in memory, none written down: which project the developer is
/// pointed at, where the case store lives, and the handlers. Everything else the
/// interface shows is read from the store or produced by the analysis.
/// <para>
/// No expanded sections, no scroll position, no window size, no "last thing you were
/// looking at". Principle IX, and none of it is missed.
/// </para>
/// </remarks>
public sealed class UiState : IDisposable
{
    /// <summary>The project errors are resolved against. Null until one is chosen.</summary>
    public string? CurrentProjectRoot { get; set; }

    /// <summary>Where the case store lives. A parameter so tests never touch the real one.</summary>
    public string StorePath { get; }

    public ProjectsHandler Projects { get; }

    public BrowseHandler Browse { get; }

    public AnalyzeHandler Analyze { get; }

    public CasesHandler Cases { get; }

    public BriefHandler Brief { get; }

    public RunHandler Run { get; }

    public AgentHandler Agent { get; }

    public SolveHandler Solve { get; }

    /// <summary>
    /// The agent runs this interface is looking after. In memory, and dies with the host.
    /// </summary>
    /// <remarks>
    /// FR-020: closing the interface ends every process it started. The poll that watches
    /// a run is also the heartbeat that keeps the host alive, so a developer who closes
    /// the tab stops both at once — which reads like a missing feature and is Principle IV.
    /// </remarks>
    public RunSession Runs { get; } = new();

    public UiState(string storePath, string? currentProjectRoot = null)
    {
        StorePath = storePath;
        CurrentProjectRoot = currentProjectRoot;

        Projects = new ProjectsHandler(this);
        Browse = new BrowseHandler();
        Analyze = new AnalyzeHandler(this);
        Cases = new CasesHandler(this);
        Brief = new BriefHandler(this);
        Run = new RunHandler(this);
        Agent = new AgentHandler(this);
        Solve = new SolveHandler(this);
    }

    /// <summary>
    /// Ends every run this interface started.
    /// </summary>
    /// <remarks>
    /// FR-020 and SC-004: closing the application leaves no process running. The job
    /// object of <c>ProcessGroup</c> is the guarantee that holds even when Backstory is
    /// killed rather than closed; this is the graceful path, and it is what also releases
    /// the handles rather than leaving them for process teardown to reclaim.
    /// <para>
    /// A run does not extend the host's life. That reads like a missing feature and is
    /// Principle IV: a run that outlived the window would be something editing the
    /// developer's source while nobody was looking.
    /// </para>
    /// </remarks>
    public void Dispose() => Runs.Dispose();
}
