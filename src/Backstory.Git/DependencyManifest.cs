using Backstory.Domain;

namespace Backstory.Git;

/// <summary>Finds when a project's dependency manifest last changed.</summary>
/// <remarks>
/// Feeds the one Section 5.1 signal that is about something other than the
/// developer's own code: "a dependency version changed since the last commit touching
/// this file". That shape — my code did not change but it broke — is among the most
/// common real causes of a failure, and among the least likely to be checked
/// unprompted, which is exactly what makes it worth surfacing.
/// </remarks>
public static class DependencyManifest
{
    /// <summary>
    /// The file that records dependency versions, per build system. One per ecosystem:
    /// the lock file where there is one, since that is what actually changes when a
    /// version moves.
    /// </summary>
    private static readonly Dictionary<BuildSystem, string[]> Manifests = new()
    {
        [BuildSystem.DotNet] = ["Directory.Packages.props", "packages.lock.json"],
        [BuildSystem.Npm] = ["package-lock.json", "yarn.lock", "pnpm-lock.yaml", "package.json"],
        [BuildSystem.Cargo] = ["Cargo.lock", "Cargo.toml"],
        [BuildSystem.Maven] = ["pom.xml"],
        [BuildSystem.Gradle] = ["gradle.lockfile", "build.gradle", "build.gradle.kts"],
        [BuildSystem.Pip] = ["requirements.txt", "poetry.lock", "pyproject.toml"],
        [BuildSystem.GoMod] = ["go.sum", "go.mod"],
    };

    /// <summary>
    /// When the manifest was last committed, or null when there is none, it has no
    /// history, or the build system was never identified.
    /// </summary>
    /// <remarks>
    /// Null is an ordinary answer rather than a failure: without a manifest there is
    /// simply no evidence for this signal, and inventing one would be a guess.
    /// </remarks>
    public static DateTimeOffset? LastChangedAt(
        string repositoryRoot, BuildSystem? buildSystem, DateTimeOffset since)
    {
        if (buildSystem is not { } system || !Manifests.TryGetValue(system, out var candidates))
        {
            return null;
        }

        DateTimeOffset? newest = null;

        foreach (var candidate in candidates)
        {
            var path = Path.Combine(repositoryRoot, candidate);
            if (!File.Exists(path))
            {
                continue;
            }

            var (commits, _) = HistoryReader.Read(repositoryRoot, path, since);
            if (commits.Count == 0)
            {
                continue;
            }

            // Commits arrive newest first.
            if (newest is null || commits[0].AuthoredAt > newest)
            {
                newest = commits[0].AuthoredAt;
            }
        }

        return newest;
    }
}
