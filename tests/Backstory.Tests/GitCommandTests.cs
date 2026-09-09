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
    [InlineData("status")]
    public void AllowsTheFiveReadOnlyQueries(string subcommand)
    {
        // Reaching the process at all is the assertion; the query itself may fail
        // because the temp directory is not a repository, and that is fine.
        var exception = Record.Exception(() => GitCommand.Run(Path.GetTempPath(), [subcommand, "--help"]));

        Assert.Null(exception);
    }

    /// <summary>
    /// The allowlist grew by one in Week 4, and this is the reason it had to.
    /// </summary>
    /// <remarks>
    /// A file the agent <b>created</b> is untracked, so it has nothing to diff against
    /// and no other permitted query can see it — while creating a file is an entirely
    /// ordinary thing for an agent to do, and FR-025 says every changed file appears in
    /// the solution. This test fails if somebody removes <c>status</c> as unnecessary.
    /// </remarks>
    [Fact]
    public void StatusSeesAnUntrackedFileThatDiffCannot()
    {
        using var repository = new GitRepositoryFixture();
        repository.Write("kept.txt", "committed\n");
        repository.Commit("first");

        repository.Write("created-by-the-agent.txt", "new\n");

        var diff = GitCommand.Run(repository.Root, ["diff", "--name-only"]);
        var status = GitCommand.Run(repository.Root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"]);

        Assert.True(diff.Ok);
        Assert.DoesNotContain("created-by-the-agent.txt", diff.Stdout, StringComparison.Ordinal);

        Assert.True(status.Ok);
        Assert.Contains("created-by-the-agent.txt", status.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// The porcelain format is parsed, not the human one.
    /// </summary>
    /// <remarks>
    /// <c>-z</c> because a path can contain a newline or a quote, which the human format
    /// escapes and the porcelain format does not. Captured text is exactly where a
    /// hostile filename would come from, and a parser that unquoted by hand would be one
    /// more thing to get subtly wrong.
    /// </remarks>
    [Fact]
    public void SnapshotSeesACreatedFileAndAModifiedOne()
    {
        using var repository = new GitRepositoryFixture();
        repository.Write("tracked.txt", "one\n");
        repository.Commit("first");

        var before = WorkingTreeSnapshot.Take(repository.Root);

        repository.Write("tracked.txt", "one\ntwo\n");
        repository.Write("added.txt", "new\n");

        var after = WorkingTreeSnapshot.Take(repository.Root);
        var changed = after.ChangedSince(before);

        Assert.True(before.Available);
        Assert.Contains("tracked.txt", changed);
        Assert.Contains("added.txt", changed);
        Assert.True(after.IsUntracked("added.txt"));
        Assert.False(after.IsUntracked("tracked.txt"));
    }

    /// <summary>
    /// The case the status letter alone cannot see, and the commonest one in this product.
    /// </summary>
    /// <remarks>
    /// The file with uncommitted changes is the one ranked first and handed to the agent,
    /// so "already modified, then modified again" is the normal shape of a successful run.
    /// Its porcelain code is <c>" M"</c> at both ends; only the content stamp separates
    /// them. Without this, the headline case of the whole week would show an empty diff.
    /// </remarks>
    [Fact]
    public void SnapshotSeesAnAlreadyDirtyFileEditedAgain()
    {
        using var repository = new GitRepositoryFixture();
        repository.Write("dirty.txt", "one\n");
        repository.Commit("first");

        var path = repository.Write("dirty.txt", "one\ndeveloper edit\n");

        var before = WorkingTreeSnapshot.Take(repository.Root);

        repository.Write("dirty.txt", "one\ndeveloper edit\nagent edit\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(1));

        var after = WorkingTreeSnapshot.Take(repository.Root);

        Assert.Contains("dirty.txt", after.ChangedSince(before));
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
