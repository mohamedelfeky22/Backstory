using Backstory.Domain;

namespace Backstory.Git;

/// <summary>Whether a directory is a Git work tree, and where its root is.</summary>
public readonly record struct GitProbeResult(
    bool IsWorkTree,
    string? RepositoryRoot,
    GitAvailability Availability,
    string? Reason,
    bool HasCommits = false);

/// <summary>Answers "can we ask Git anything about this project at all?".</summary>
public static class GitProbe
{
    /// <summary>
    /// Probes the project root. Never throws: every failure becomes an availability
    /// and a reason, because FR-006 and FR-007 require an absence to be explained
    /// rather than to look like an empty result.
    /// </summary>
    public static GitProbeResult Probe(string projectRoot)
    {
        var inside = GitCommand.Run(projectRoot, ["rev-parse", "--is-inside-work-tree"]);

        switch (inside.Outcome)
        {
            case GitOutcome.GitNotFound:
                return new GitProbeResult(false, null, GitAvailability.GitNotFound,
                    "the git binary could not be started");

            case GitOutcome.TimedOut:
                return new GitProbeResult(false, null, GitAvailability.TimedOut,
                    "git did not respond within the time budget");

            case GitOutcome.Failed:
                // The usual cause is simply that this is not a repository, which is an
                // ordinary situation rather than an error.
                return new GitProbeResult(false, null, GitAvailability.NotARepository,
                    "this project is not a git work tree");
        }

        if (!inside.Stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return new GitProbeResult(false, null, GitAvailability.NotARepository,
                "this project is not a git work tree");
        }

        var top = GitCommand.Run(projectRoot, ["rev-parse", "--show-toplevel"]);
        if (!top.Ok)
        {
            return new GitProbeResult(false, null, GitAvailability.QueryFailed,
                "git could not report the repository root");
        }

        // Asked once for the whole analysis rather than inferred per file. A
        // repository somebody has just run "git init" in answers every history query
        // with a failure, and "this repository has no commits yet" is a different fact
        // from "this file is not tracked" - worth one spawn to be able to say which.
        var head = GitCommand.Run(projectRoot, ["rev-parse", "--verify", "--quiet", "HEAD"]);

        return new GitProbeResult(
            true, top.Stdout.Trim(), GitAvailability.Available, null, head.Ok && head.Stdout.Trim().Length > 0);
    }
}
