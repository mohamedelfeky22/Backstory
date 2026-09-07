using Backstory.Domain;

namespace Backstory.Resolution;

/// <summary>Thrown when a project root cannot be used at all.</summary>
/// <remarks>
/// Distinct from an unresolved frame, which is a result rather than an error. This
/// stops the run, and Backstory.Cli maps it to exit code 2.
/// </remarks>
public sealed class ProjectRootException(string message) : Exception(message);

/// <summary>Validates a project root and reports what was found there.</summary>
public static class ProjectDetector
{
    /// <summary>Filename or extension markers that identify a stack.</summary>
    /// <remarks>
    /// Checked in order, so the more specific entries come first. A .sln before a
    /// .csproj: both indicate .NET, but a solution file is the stronger signal that
    /// this is the repository root.
    /// </remarks>
    private static readonly (string Match, bool IsExtension, Language Language, BuildSystem Build)[] Markers =
    [
        (".sln", true, Language.CSharp, BuildSystem.DotNet),
        (".slnx", true, Language.CSharp, BuildSystem.DotNet),
        (".csproj", true, Language.CSharp, BuildSystem.DotNet),
        ("go.mod", false, Language.Go, BuildSystem.GoMod),
        ("Cargo.toml", false, Language.Rust, BuildSystem.Cargo),
        ("pom.xml", false, Language.Java, BuildSystem.Maven),
        ("build.gradle", false, Language.Java, BuildSystem.Gradle),
        ("build.gradle.kts", false, Language.Java, BuildSystem.Gradle),
        ("tsconfig.json", false, Language.TypeScript, BuildSystem.Npm),
        ("package.json", false, Language.JavaScript, BuildSystem.Npm),
        ("pyproject.toml", false, Language.Python, BuildSystem.Pip),
        ("requirements.txt", false, Language.Python, BuildSystem.Pip),
    ];

    /// <summary>
    /// Validates the root and detects the stack (FR-001, FR-002, FR-003).
    /// </summary>
    /// <remarks>
    /// Validation failure throws. Detection failure does not: a project whose
    /// language cannot be identified still analyses fine through the generic parser,
    /// so DetectedLanguage simply stays null.
    /// </remarks>
    public static ProjectInfo Detect(string root)
    {
        var absolute = Path.GetFullPath(root);

        if (File.Exists(absolute))
        {
            throw new ProjectRootException($"{absolute} is a file, not a directory");
        }

        if (!Directory.Exists(absolute))
        {
            throw new ProjectRootException($"{absolute} does not exist");
        }

        string[] entries;
        try
        {
            entries = Directory.GetFileSystemEntries(absolute);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProjectRootException($"{absolute} is not readable");
        }

        var names = new string[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            names[i] = Path.GetFileName(entries[i]);
        }

        var (language, build) = DetectStack(names);

        return new ProjectInfo
        {
            Root = absolute,
            IsGitWorkingTree = IsGitWorkingTree(absolute),
            DetectedLanguage = language,
            BuildSystem = build,
        };
    }

    /// <summary>
    /// Whether the root looks like a git working tree.
    /// </summary>
    /// <remarks>
    /// Looks for .git on disk and never executes git - Principle VI forbids running
    /// project commands, and a directory listing answers the question just as well. A
    /// .git file rather than a directory is a worktree or submodule, which counts.
    /// </remarks>
    private static bool IsGitWorkingTree(string root)
    {
        var git = Path.Combine(root, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    private static (Language?, BuildSystem?) DetectStack(string[] names)
    {
        foreach (var (match, isExtension, language, build) in Markers)
        {
            foreach (var name in names)
            {
                var hit = isExtension
                    ? Path.GetExtension(name).Equals(match, StringComparison.OrdinalIgnoreCase)
                    : name.Equals(match, StringComparison.OrdinalIgnoreCase);

                if (hit)
                {
                    return (language, build);
                }
            }
        }

        return (null, null);
    }
}
