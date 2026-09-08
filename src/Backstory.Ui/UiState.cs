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
public sealed class UiState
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

    public UiState(string storePath, string? currentProjectRoot = null)
    {
        StorePath = storePath;
        CurrentProjectRoot = currentProjectRoot;

        Projects = new ProjectsHandler(this);
        Browse = new BrowseHandler();
        Analyze = new AnalyzeHandler(this);
        Cases = new CasesHandler(this);
        Brief = new BriefHandler(this);
    }
}
