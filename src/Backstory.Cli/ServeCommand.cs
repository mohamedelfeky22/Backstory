using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Cli;

/// <summary>Starts the local interface and reports where it is.</summary>
/// <remarks>
/// <b>It does not open a browser.</b> Launching one is starting a process, and
/// Principle VI names the only two executions permitted: read-only Git queries, and
/// the configured agent subprocess. A browser is neither, so Backstory prints its URL
/// and the developer clicks it — which is how Vite, Storybook and most of the tools
/// already on their machine behave, and costs a click against a 45-second budget.
/// <para>
/// Auto-opening would need a deliberate amendment to Principle VI. That is a decision
/// to take in the open, not one to slip into a delivery-layer convenience.
/// </para>
/// </remarks>
internal static class ServeCommand
{
    internal static int Run()
    {
        using var host = new LocalHost();

        // Reopen on the project last used, so an existing developer never sees the
        // chooser again (FR-003). A first run has nothing here and gets the chooser.
        var storePath = CaseStore.DefaultPath();
        string? current;

        using (var store = new CaseStore(storePath))
        {
            current = store.History.ListProjects().FirstOrDefault()?.Root;
        }

        // Disposed when serving ends, however it ends: every agent this interface started
        // dies with it (FR-020). Ctrl+C, the lifetime timeout and an exception all land
        // here, because `using` runs on the way out of the method rather than on the happy
        // path only.
        using var state = new UiState(storePath, current);
        var router = new Router(host, state);

        // ASCII, deliberately. InvariantGlobalization is on and the console codepage is
        // whatever the developer's terminal happens to be: an em dash arrives as "-" and
        // an arrow vanishes entirely, which left the URL line indented under nothing.
        // The first thing a developer sees is not the place to find that out.
        Console.Out.WriteLine("backstory - the analysis view");
        Console.Out.WriteLine();
        Console.Out.WriteLine($"  -> {host.Url}");
        Console.Out.WriteLine();
        Console.Out.WriteLine("  Open that address. Backstory stops when you close the tab.");
        Console.Out.WriteLine("  Everything stays on this machine.");
        Console.Out.WriteLine();

        using var stopping = new CancellationTokenSource();

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopping.Cancel();
        };

        host.RunAsync(router, stopping.Token).GetAwaiter().GetResult();

        Console.Out.WriteLine("backstory: stopped.");
        return 0;
    }
}
