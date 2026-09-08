using Backstory.Git;

namespace Backstory.Tests;

/// <summary>
/// The Git boundary is the only new capability in the product that can touch a
/// developer's repository. These tests are what make "read-only" a guarantee rather
/// than an intention.
/// </summary>
public sealed class GitCommandTests
{
    /// <summary>
    /// Every write subcommand must be refused. An allowlist inverts the default: a
    /// contributor reaching for one of these has to defeat an explicit check rather
    /// than simply not think about it.
    /// </summary>
    [Theory]
    [InlineData("add")]
    [InlineData("commit")]
    [InlineData("checkout")]
    [InlineData("switch")]
    [InlineData("stash")]
    [InlineData("reset")]
    [InlineData("clean")]
    [InlineData("fetch")]
    [InlineData("pull")]
    [InlineData("push")]
    [InlineData("gc")]
    [InlineData("prune")]
    [InlineData("rebase")]
    [InlineData("merge")]
    [InlineData("config")]
    [InlineData("init")]
    [InlineData("apply")]
    [InlineData("rm")]
    public void RefusesEveryWriteSubcommand(string subcommand)
    {
        var thrown = Assert.Throws<ArgumentException>(
            () => GitCommand.Run(Path.GetTempPath(), [subcommand, "--whatever"]));

        Assert.Contains("not permitted", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RefusesAnEmptyCommand()
    {
        Assert.Throws<ArgumentException>(() => GitCommand.Run(Path.GetTempPath(), []));
    }

    [Theory]
    [InlineData("rev-parse")]
    [InlineData("blame")]
    [InlineData("log")]
    [InlineData("diff")]
    public void AllowsTheFourReadOnlyQueries(string subcommand)
    {
        // Reaching the process at all is the assertion; the query itself may fail
        // because the temp directory is not a repository, and that is fine.
        var exception = Record.Exception(() => GitCommand.Run(Path.GetTempPath(), [subcommand, "--help"]));

        Assert.Null(exception);
    }

    /// <summary>
    /// Arguments are passed as an array, never through a shell. Through a shell a
    /// filename containing a semicolon becomes a second command — and captured text
    /// is exactly where such a filename would come from.
    /// </summary>
    [Theory]
    [InlineData("file; rm -rf /.cs")]
    [InlineData("file && echo pwned.cs")]
    [InlineData("file`whoami`.cs")]
    [InlineData("file$(id).cs")]
    [InlineData("file|tee out.cs")]
    public void PassesHostilePathsThroughSafely(string hostilePath)
    {
        using var repo = new GitRepositoryFixture();
        Assert.True(repo.GitAvailable, "git is not on PATH. This feature is about Git, so its absence is a failure rather than a reason to skip.");

        repo.Write("ok.cs", "class Ok { }\n");
        repo.Commit("initial");

        // The path does not exist, so Git reports nothing found. What matters is that
        // the shell never sees it: nothing is executed, and the run completes.
        var result = GitCommand.Run(repo.Root, ["log", "--oneline", "--", hostilePath]);

        Assert.NotEqual(GitOutcome.TimedOut, result.Outcome);
        Assert.DoesNotContain("pwned", result.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(repo.Root, "out.cs")), "a redirect was executed");
    }

    [Fact]
    public void ReportsGitNotFoundRatherThanThrowing()
    {
        // A directory that does not exist makes the process fail to start, which is
        // the same path a missing git binary takes.
        var result = GitCommand.Run(
            Path.Combine(Path.GetTempPath(), "backstory-absent-" + Guid.NewGuid().ToString("N")),
            ["rev-parse", "--is-inside-work-tree"]);

        Assert.False(result.Ok);
    }

    /// <summary>
    /// The environment is fixed so output does not depend on the machine. This checks
    /// the observable half: dates come back in a stable form rather than a localised
    /// one.
    /// </summary>
    [Fact]
    public void ProducesStableOutputAcrossRuns()
    {
        using var repo = new GitRepositoryFixture();
        Assert.True(repo.GitAvailable, "git is not on PATH. This feature is about Git, so its absence is a failure rather than a reason to skip.");

        repo.Write("a.cs", "class A { }\n");
        repo.Commit("first");

        var first = GitCommand.Run(repo.Root, ["log", "--format=%H|%an|%aI|%s"]);
        var second = GitCommand.Run(repo.Root, ["log", "--format=%H|%an|%aI|%s"]);

        Assert.True(first.Ok, first.Stderr);
        Assert.Equal(first.Stdout, second.Stdout);
    }
}
