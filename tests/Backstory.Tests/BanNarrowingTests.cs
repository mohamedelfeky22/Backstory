namespace Backstory.Tests;

/// <summary>
/// Asserts the Week 2 ban narrowing stays narrow.
/// </summary>
/// <remarks>
/// Week 1 banned process execution, file writes and the clock everywhere. Week 2
/// needs all three, and narrowed each to the one project with a reason rather than
/// lifting it. That narrowing is the whole governance story of this feature, and it
/// is the kind of thing that widens a project at a time until nobody can say what
/// the program is allowed to do.
/// <para>
/// A ban list that has quietly widened is worse than no ban list, because it still
/// reads like a guarantee. These tests are what make the guarantee true tomorrow as
/// well as today.
/// </para>
/// </remarks>
public sealed class BanNarrowingTests
{
    private static readonly string Src = Path.Combine(TestPaths.RepositoryRoot, "src");

    private static IEnumerable<(string Project, string File, string Text)> SourceFiles()
    {
        foreach (var path in Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories))
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var relative = Path.GetRelativePath(Src, path);
            var project = relative.Split(Path.DirectorySeparatorChar)[0];
            yield return (project, Path.GetFileName(path), File.ReadAllText(path));
        }
    }

    /// <summary>
    /// Principle VI permits three executions. It does not permit the capability to run
    /// anything to spread through the codebase.
    /// </summary>
    /// <remarks>
    /// Three projects from Week 4, and they are separate on purpose. Each is confined
    /// differently: <c>Backstory.Git</c> may run four named subcommands and nothing else;
    /// <c>Backstory.Agent</c> runs one profile the developer configured in advance;
    /// <c>Backstory.Wrapper</c> runs the argument vector they just typed. Merging any
    /// pair would leave one list where three guarantees used to be, and the widest of
    /// them would win.
    /// </remarks>
    [Fact]
    public void OnlyThreeProjectsStartProcesses()
    {
        string[] permitted = ["Backstory.Git", "Backstory.Agent", "Backstory.Wrapper"];

        var offenders = SourceFiles()
            .Where(f => !permitted.Contains(f.Project))
            .Where(f => f.Text.Contains("System.Diagnostics.Process", StringComparison.Ordinal)
                     || f.Text.Contains("ProcessStartInfo", StringComparison.Ordinal))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "process execution outside the three confined projects: " + string.Join(", ", offenders) +
            ". Principle VI names read-only git queries and the agent subprocess; the wrapper runs " +
            "only what the developer typed. Nothing else may start anything.");
    }

    /// <summary>
    /// Determinism survives time-relative signals only because the clock is read once,
    /// at the edge, and passed inward. An inner layer reading its own clock would
    /// break SC-013 and could also produce internally inconsistent timings within a
    /// single slow run.
    /// </summary>
    /// <remarks>
    /// Two projects, not one, from Week 3: the interface is a delivery layer beside
    /// the CLI, and it reads the clock once per request for the same reason the CLI
    /// reads it once per command. A host that read it at startup instead would report
    /// every recency as of launch — "changed 6 minutes ago" would mean six minutes
    /// before the window opened.
    /// </remarks>
    [Fact]
    public void OnlyTheDeliveryLayersReadTheClock()
    {
        var offenders = SourceFiles()
            .Where(f => f.Project is not ("Backstory.Cli" or "Backstory.Ui"))
            .Where(f => f.Text.Contains("DateTime.UtcNow", StringComparison.Ordinal)
                     || f.Text.Contains("DateTime.Now", StringComparison.Ordinal)
                     || f.Text.Contains("DateTimeOffset.UtcNow", StringComparison.Ordinal)
                     || f.Text.Contains("DateTimeOffset.Now", StringComparison.Ordinal))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "clock read outside the delivery layers: " + string.Join(", ", offenders) +
            ". The analysis is told the time; it does not ask.");
    }

    /// <summary>
    /// Principle VI forbids writing to the user's source files. Only the projects that
    /// own a location Backstory may write to are permitted the API at all.
    /// </summary>
    /// <remarks>
    /// Three from Week 4, and the third is the smallest grant of the set:
    /// <c>Backstory.Briefs</c> writes a brief to <c>.backstory/briefs/</c> and does nothing
    /// else. It exists because both delivery projects need that one file written — the CLI
    /// when asked for a brief, the interface so an agent configured to read a file has one —
    /// and the alternative was granting the whole write surface to the project that also
    /// holds the listener.
    /// <para>
    /// A compile-time ban cannot tell one directory from another, which is why
    /// <c>BriefWriter</c> carries a runtime path guard as well.
    /// </para>
    /// </remarks>
    [Fact]
    public void OnlyTheWriterProjectsWriteFiles()
    {
        string[] writers = ["File.WriteAllText", "File.WriteAllBytes", "File.AppendAllText", "new StreamWriter"];

        var offenders = SourceFiles()
            .Where(f => f.Project is not ("Backstory.Memory" or "Backstory.Cli" or "Backstory.Briefs"))
            .Where(f => writers.Any(w => f.Text.Contains(w, StringComparison.Ordinal)))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "file writes outside the writer projects: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// The narrowed lists must still carry the bans they are not narrowing. It would
    /// be easy to copy a list, delete the line that was in the way, and lose four
    /// unrelated guarantees with it.
    /// </summary>
    [Theory]
    [InlineData("BannedSymbols.Git.txt")]
    [InlineData("BannedSymbols.Agent.txt")]
    [InlineData("BannedSymbols.Wrapper.txt")]
    [InlineData("BannedSymbols.Writer.txt")]
    [InlineData("BannedSymbols.Cli.txt")]
    [InlineData("BannedSymbols.Ui.txt")]
    public void EveryNarrowedListStillBansOutboundNetworking(string listName)
    {
        var list = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, listName));

        foreach (var banned in new[] { "HttpClient", "Socket", "WebClient", "WebRequest", "Dns" })
        {
            Assert.True(list.Contains(banned, StringComparison.Ordinal),
                $"{listName} no longer bans {banned}. Principle III admits no exception for any project.");
        }
    }

    /// <summary>
    /// Only the three execution lists relax the process ban; every other shipping list
    /// must still carry it.
    /// </summary>
    /// <remarks>
    /// <c>BannedSymbols.Tests.txt</c> is not in this theory and never was: the Git
    /// fixtures build real repositories by running real Git, so the test project has
    /// relaxed this since Week 2. It ships nothing, and <see cref="OnlyThreeProjectsStartProcesses"/>
    /// scans <c>src</c> alone for that reason.
    /// </remarks>
    [Theory]
    [InlineData("BannedSymbols.Writer.txt")]
    [InlineData("BannedSymbols.Cli.txt")]
    [InlineData("BannedSymbols.Ui.txt")]
    [InlineData("BannedSymbols.txt")]
    public void OnlyTheExecutionListsRelaxProcess(string listName)
    {
        var list = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, listName));

        Assert.Contains("System.Diagnostics.Process", list, StringComparison.Ordinal);
    }

    /// <summary>
    /// The two Week 4 lists relax <c>Process</c> and nothing else.
    /// </summary>
    /// <remarks>
    /// The failure this catches is somebody copying a list, deleting the line that was
    /// in the way, and losing four unrelated guarantees with it. The file-write ban is
    /// the one that matters most here: the agent edits code, and Backstory does not.
    /// </remarks>
    [Theory]
    [InlineData("BannedSymbols.Agent.txt")]
    [InlineData("BannedSymbols.Wrapper.txt")]
    public void TheExecutionListsRelaxProcessAndNothingElse(string listName)
    {
        var list = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, listName));

        Assert.DoesNotContain("System.Diagnostics.Process", list, StringComparison.Ordinal);

        foreach (var banned in new[]
                 {
                     "System.Net.Http.HttpClient",
                     "System.Net.Sockets.Socket",
                     "System.Net.WebRequest",
                     "System.Net.Dns",
                     "System.Net.HttpListener",
                     "System.IO.File.WriteAllText",
                     "System.IO.File.Delete",
                     "System.DateTime.get_UtcNow",
                     "System.Random",
                     "System.Activator",
                 })
        {
            Assert.True(list.Contains(banned, StringComparison.Ordinal),
                $"{listName} no longer bans {banned}. It relaxes process execution and nothing else.");
        }
    }

    /// <summary>
    /// The default list still applies to every project that did not opt out, so the
    /// narrowing cannot be achieved by accidentally opting everything in.
    /// </summary>
    [Fact]
    public void ExactlySevenProjectsOptOutOfTheDefaultBans()
    {
        string[] markers =
        [
            "BackstoryGitProject",
            "BackstoryAgentProject",
            "BackstoryWrapperProject",
            "BackstoryWriterProject",
            "BackstoryCliProject",
            "BackstoryUiProject",
        ];

        var optedOut = Directory
            .EnumerateFiles(Src, "*.csproj", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Count(text => markers.Any(m => text.Contains(m, StringComparison.Ordinal)));

        Assert.True(optedOut == 7,
            $"{optedOut} projects opt out of the default ban list; exactly 7 should " +
            "(Git, Agent, Wrapper, Memory, Briefs, Cli, Ui).");
    }

    /// <summary>
    /// Only the interface may listen, and it may still not dial out.
    /// </summary>
    /// <remarks>
    /// This ban did not exist until Week 3, and its absence is why it matters. The
    /// research spike compiled an <c>HttpListener</c> clean under the default list:
    /// every outbound type was banned and nothing at all stopped a project opening a
    /// port. The guarantee read stronger than it was, which is the worst state for a
    /// ban list to be in.
    /// <para>
    /// Listening is not dialling — Principle III is about direction — so the capability
    /// is granted to exactly one project and refused everywhere else, on the same
    /// reasoning that put <c>Process</c> in <c>Backstory.Git</c> alone.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("BannedSymbols.txt")]
    [InlineData("BannedSymbols.Git.txt")]
    [InlineData("BannedSymbols.Agent.txt")]
    [InlineData("BannedSymbols.Wrapper.txt")]
    [InlineData("BannedSymbols.Writer.txt")]
    [InlineData("BannedSymbols.Cli.txt")]
    [InlineData("BannedSymbols.Tests.txt")]
    public void EveryListButTheUiListBansListening(string listName)
    {
        var list = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, listName));

        Assert.Contains("System.Net.HttpListener", list, StringComparison.Ordinal);
    }

    /// <summary>The interface project is the one exception, and only for listening.</summary>
    [Fact]
    public void TheUiListRelaxesListeningAndNothingElse()
    {
        var ui = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, "BannedSymbols.Ui.txt"));

        Assert.DoesNotContain("System.Net.HttpListener", ui, StringComparison.Ordinal);

        // Everything else it inherits stays. A list that relaxed one ban by being
        // shorter everywhere would pass the test above and mean nothing.
        foreach (var banned in new[]
                 {
                     "System.Diagnostics.Process",
                     "System.Net.Http.HttpClient",
                     "System.Net.Sockets.Socket",
                     "System.Net.WebRequest",
                     "System.Net.Dns",
                     "System.IO.File.WriteAllText",
                     "System.Random",
                     "System.Activator",
                 })
        {
            Assert.True(ui.Contains(banned, StringComparison.Ordinal),
                $"BannedSymbols.Ui.txt no longer bans {banned}. It relaxes listening and nothing else.");
        }
    }

    /// <summary>
    /// Only the interface starts a listener, whatever the ban list would allow.
    /// </summary>
    [Fact]
    public void OnlyTheUiProjectListens()
    {
        var offenders = SourceFiles()
            .Where(f => f.Project != "Backstory.Ui")
            .Where(f => f.Text.Contains("HttpListener", StringComparison.Ordinal))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "a listener outside Backstory.Ui: " + string.Join(", ", offenders) +
            ". One project serves the interface; the rest cannot open a port.");
    }
}
