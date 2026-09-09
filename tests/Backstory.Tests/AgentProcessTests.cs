using Backstory.Agent;
using Backstory.Domain;

namespace Backstory.Tests;

/// <summary>
/// The agent is run exactly as configured, and nothing more.
/// </summary>
/// <remarks>
/// <c>GitCommand</c> confines by allowlist: four subcommands, everything else refused.
/// An agent runner cannot do that — the whole point is that the developer names a command
/// Backstory has never heard of — so what confines this one is that it runs the profile
/// <b>verbatim</b>. These tests are that guarantee: no argument added, none reordered,
/// none inferred, and never a shell.
/// </remarks>
public sealed class AgentProcessTests
{
    private static AgentProfile Profile(params string[] args) => new()
    {
        Label = "Test agent",
        Command = "agent",
        Args = args,
    };

    /// <summary>The default, and the reason it is the default.</summary>
    /// <remarks>
    /// A command-line argument is readable in the machine's process list for the life of
    /// the run, by anything running as the same user — and the brief is the densest single
    /// document of the developer's private context this product produces.
    /// </remarks>
    [Fact]
    public void TheBriefGoesToStandardInputUnlessAskedOtherwise()
    {
        var invocation = AgentInvocationBuilder.Build(Profile("--print"), "C:\\proj", "THE BRIEF", "C:\\proj\\b.md");

        Assert.True(invocation.Ok);
        Assert.Equal("THE BRIEF", invocation.StandardInput);
        Assert.Equal(["--print"], invocation.Args);
    }

    [Fact]
    public void TheBriefPlaceholderBecomesTheArgument()
    {
        var invocation = AgentInvocationBuilder.Build(Profile("-p", "{brief}"), "C:\\proj", "THE BRIEF", "C:\\proj\\b.md");

        Assert.True(invocation.Ok);
        Assert.Null(invocation.StandardInput);
        Assert.Equal(["-p", "THE BRIEF"], invocation.Args);
    }

    [Fact]
    public void TheBriefPathPlaceholderBecomesThePath()
    {
        var invocation = AgentInvocationBuilder.Build(Profile("--file", "{brief_path}"), "C:\\proj", "THE BRIEF", "C:\\proj\\b.md");

        Assert.True(invocation.Ok);
        Assert.Equal(["--file", "C:\\proj\\b.md"], invocation.Args);
    }

    /// <summary>
    /// Substitution happens on the parsed array, so a brief cannot become a second command.
    /// </summary>
    /// <remarks>
    /// The same property that protects <c>GitCommand</c> from a hostile filename, and it
    /// matters more here: a brief carries text a stranger may have written, and it is
    /// being handed to a program that can edit code and run commands.
    /// </remarks>
    [Theory]
    [InlineData("; rm -rf /")]
    [InlineData("\" && del C:\\Windows")]
    [InlineData("line one\nline two")]
    [InlineData("$(whoami)")]
    [InlineData("`id`")]
    public void AHostileBriefStaysOneArgument(string hostile)
    {
        var invocation = AgentInvocationBuilder.Build(Profile("-p", "{brief}"), "C:\\proj", hostile, "C:\\proj\\b.md");

        Assert.True(invocation.Ok);
        Assert.Equal(2, invocation.Args.Count);
        Assert.Equal(hostile, invocation.Args[1]);
    }

    /// <summary>Nothing is added, reordered or inferred (FR-005).</summary>
    [Fact]
    public void TheArgumentsAreExactlyWhatWasConfigured()
    {
        var configured = new[] { "run", "--model", "local", "--no-color" };

        var invocation = AgentInvocationBuilder.Build(Profile(configured), "C:\\proj", "brief", "C:\\proj\\b.md");

        Assert.Equal(configured, invocation.Args);
    }

    [Fact]
    public void TwoPlaceholdersAreRefusedRatherThanSubstitutedTwice()
    {
        var invocation = AgentInvocationBuilder.Build(
            Profile("-p", "{brief}", "--also", "{brief_path}"), "C:\\proj", "brief", "C:\\proj\\b.md");

        Assert.False(invocation.Ok);
        Assert.Equal(InvocationProblem.TooManyPlaceholders, invocation.Problem);
    }

    /// <summary>
    /// A brief too long for a command line is refused, never truncated.
    /// </summary>
    /// <remarks>
    /// Truncation is the worse failure: a brief cut at an arbitrary byte still looks like
    /// a brief, and the agent would act on it — reasoning about a failure whose evidence
    /// stops mid-sentence.
    /// </remarks>
    [Fact]
    public void ABriefTooLongForTheCommandLineIsRefused()
    {
        var enormous = new string('x', AgentInvocationBuilder.MaxCommandLineChars + 1);

        var invocation = AgentInvocationBuilder.Build(Profile("-p", "{brief}"), "C:\\proj", enormous, "C:\\proj\\b.md");

        Assert.False(invocation.Ok);
        Assert.Equal(InvocationProblem.BriefTooLongForCommandLine, invocation.Problem);
    }

    /// <summary>The same brief on standard input has no such limit.</summary>
    [Fact]
    public void AnEnormousBriefIsFineOnStandardInput()
    {
        var enormous = new string('x', AgentInvocationBuilder.MaxCommandLineChars * 2);

        var invocation = AgentInvocationBuilder.Build(Profile("--print"), "C:\\proj", enormous, "C:\\proj\\b.md");

        Assert.True(invocation.Ok);
        Assert.Equal(enormous, invocation.StandardInput);
    }

    [Fact]
    public void TheWorkingDirectoryDefaultsToTheProjectRoot()
    {
        var invocation = AgentInvocationBuilder.Build(Profile(), "C:\\proj", "brief", "C:\\proj\\b.md");

        Assert.Equal("C:\\proj", invocation.WorkingDirectory);
    }

    [Fact]
    public void AConfiguredWorkingDirectoryIsUsedAsGiven()
    {
        var profile = new AgentProfile
        {
            Label = "Test agent",
            Command = "agent",
            Cwd = "{project_root}",
        };

        var invocation = AgentInvocationBuilder.Build(profile, "D:\\elsewhere", "brief", "b.md");

        Assert.Equal("D:\\elsewhere", invocation.WorkingDirectory);
    }

    /// <summary>A command that is not there fails with a sentence, not an exception.</summary>
    [Fact]
    public void AMissingCommandFailsWithSomethingTheDeveloperCanAct0n()
    {
        var invocation = new AgentInvocation
        {
            Command = "definitely-not-a-real-command-4f2a",
            Args = [],
            WorkingDirectory = Path.GetTempPath(),
        };

        var process = AgentProcess.Start(invocation, out var failure);

        Assert.Null(process);
        Assert.NotNull(failure);
        Assert.Contains("definitely-not-a-real-command-4f2a", failure, StringComparison.Ordinal);
    }
}
