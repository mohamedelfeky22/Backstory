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
    /// Principle VI permits read-only Git queries. It does not permit the capability
    /// to run anything to spread through the codebase.
    /// </summary>
    [Fact]
    public void OnlyTheGitProjectStartsProcesses()
    {
        var offenders = SourceFiles()
            .Where(f => f.Project != "Backstory.Git")
            .Where(f => f.Text.Contains("System.Diagnostics.Process", StringComparison.Ordinal)
                     || f.Text.Contains("ProcessStartInfo", StringComparison.Ordinal))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "process execution outside Backstory.Git: " + string.Join(", ", offenders) +
            ". Principle VI permits read-only git queries, confined to one project on purpose.");
    }

    /// <summary>
    /// Determinism survives time-relative signals only because the clock is read once,
    /// at the edge, and passed inward. An inner layer reading its own clock would
    /// break SC-013 and could also produce internally inconsistent timings within a
    /// single slow run.
    /// </summary>
    [Fact]
    public void OnlyTheCliReadsTheClock()
    {
        var offenders = SourceFiles()
            .Where(f => f.Project != "Backstory.Cli")
            .Where(f => f.Text.Contains("DateTime.UtcNow", StringComparison.Ordinal)
                     || f.Text.Contains("DateTime.Now", StringComparison.Ordinal)
                     || f.Text.Contains("DateTimeOffset.UtcNow", StringComparison.Ordinal)
                     || f.Text.Contains("DateTimeOffset.Now", StringComparison.Ordinal))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "clock read outside Backstory.Cli: " + string.Join(", ", offenders) +
            ". The analysis is told the time; it does not ask.");
    }

    /// <summary>
    /// Principle VI forbids writing to the user's source files. Only the two projects
    /// that own a location Backstory may write to are permitted the API at all.
    /// </summary>
    [Fact]
    public void OnlyMemoryAndCliWriteFiles()
    {
        string[] writers = ["File.WriteAllText", "File.WriteAllBytes", "File.AppendAllText", "new StreamWriter"];

        var offenders = SourceFiles()
            .Where(f => f.Project is not ("Backstory.Memory" or "Backstory.Cli"))
            .Where(f => writers.Any(w => f.Text.Contains(w, StringComparison.Ordinal)))
            .Select(f => $"{f.Project}/{f.File}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "file writes outside Backstory.Memory and Backstory.Cli: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// The narrowed lists must still carry the bans they are not narrowing. It would
    /// be easy to copy a list, delete the line that was in the way, and lose four
    /// unrelated guarantees with it.
    /// </summary>
    [Theory]
    [InlineData("BannedSymbols.Git.txt")]
    [InlineData("BannedSymbols.Writer.txt")]
    [InlineData("BannedSymbols.Cli.txt")]
    public void EveryNarrowedListStillBansTheNetwork(string listName)
    {
        var list = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, listName));

        foreach (var banned in new[] { "HttpClient", "Socket", "WebClient", "WebRequest", "Dns" })
        {
            Assert.True(list.Contains(banned, StringComparison.Ordinal),
                $"{listName} no longer bans {banned}. Principle III admits no exception for any project.");
        }
    }

    /// <summary>
    /// Only Backstory.Git relaxes the process ban; the other two narrowed lists must
    /// still carry it.
    /// </summary>
    [Theory]
    [InlineData("BannedSymbols.Writer.txt")]
    [InlineData("BannedSymbols.Cli.txt")]
    [InlineData("BannedSymbols.txt")]
    public void OnlyTheGitListRelaxesProcess(string listName)
    {
        var list = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot, listName));

        Assert.Contains("System.Diagnostics.Process", list, StringComparison.Ordinal);
    }

    /// <summary>
    /// The default list still applies to every project that did not opt out, so the
    /// narrowing cannot be achieved by accidentally opting everything in.
    /// </summary>
    [Fact]
    public void AtMostThreeProjectsOptOutOfTheDefaultBans()
    {
        var optedOut = Directory
            .EnumerateFiles(Src, "*.csproj", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Count(text => text.Contains("BackstoryGitProject", StringComparison.Ordinal)
                        || text.Contains("BackstoryWriterProject", StringComparison.Ordinal)
                        || text.Contains("BackstoryCliProject", StringComparison.Ordinal));

        Assert.True(optedOut == 3,
            $"{optedOut} projects opt out of the default ban list; exactly 3 should (Git, Memory, Cli).");
    }
}
