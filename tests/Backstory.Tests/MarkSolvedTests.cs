using Backstory.Cli;

namespace Backstory.Tests;

/// <summary>
/// What <c>--mark-solved</c> does to the two stateful stages.
/// </summary>
/// <remarks>
/// The flag ran the full analysis first, which recorded a fresh occurrence, and then
/// marked it solved. Defensible in the narrow sense — the developer did paste an
/// error — but it meant the count of how often an error struck grew by one every time
/// somebody declared it fixed, and that count is what the brief shows a developer to
/// argue an error is recurring. A flag whose whole meaning is "this is finished"
/// should not be the thing that inflates it.
/// <para>
/// Asserted against the options the flags produce rather than by running the CLI end
/// to end, because the decision is in the mapping and a full run would need a real
/// project, a real store and a captured console to observe the same fact.
/// </para>
/// </remarks>
public sealed class MarkSolvedTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private static Backstory.Analysis.AnalysisOptions For(params string[] args) =>
        CommandLineOptions.Parse(args).ToAnalysisOptions("System.Exception: boom", Now, []);

    [Fact]
    public void MarkSolvedRecordsNoFreshOccurrence()
    {
        Assert.False(For("--mark-solved").IncludeMemory);
    }

    /// <summary>
    /// And gathers no evidence it would only throw away.
    /// </summary>
    /// <remarks>
    /// The signature comes out of parsing the error; Git contributes nothing to it.
    /// Gathering it anyway would spawn a subprocess per implicated file to answer a
    /// question nobody asked.
    /// </remarks>
    [Fact]
    public void MarkSolvedSkipsTheGitStage()
    {
        Assert.False(For("--mark-solved").IncludeGit);
    }

    /// <summary>An ordinary run is unaffected: both stages stay on by default.</summary>
    [Fact]
    public void AnOrdinaryRunKeepsBothStages()
    {
        var options = For();

        Assert.True(options.IncludeGit);
        Assert.True(options.IncludeMemory);
    }

    [Theory]
    [InlineData("--no-git", true, false)]
    [InlineData("--no-memory", false, true)]
    public void TheExplicitFlagsStillTurnTheirOwnStageOff(string flag, bool memory, bool git)
    {
        var options = For(flag);

        Assert.Equal(memory, options.IncludeMemory);
        Assert.Equal(git, options.IncludeGit);
    }

    /// <summary>The rest of the surface survives the mapping.</summary>
    [Fact]
    public void CarriesTheRemainingOptionsThrough()
    {
        var options = CommandLineOptions.Parse(["--project", "D:/some/project", "--context", "4", "--since", "48h"])
            .ToAnalysisOptions("input text", Now, ["a-secret"]);

        Assert.Equal("D:/some/project", options.ProjectRoot);
        Assert.Equal("input text", options.Input);
        Assert.Equal(4, options.Context);
        Assert.Equal(TimeSpan.FromHours(48), options.RecencyWindow);
        Assert.Equal(Now, options.Now);
        Assert.Equal(["a-secret"], options.DenyList);
    }
}
