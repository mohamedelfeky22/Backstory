namespace Backstory.Tests;

/// <summary>
/// Enforces the File discipline section of CLAUDE.md.
/// </summary>
/// <remarks>
/// Written as a test rather than a shell script so it runs wherever dotnet test
/// runs, on any platform, with no extra tooling. The Go version of this guard was a
/// bash script that never ran on the Windows machine it was written for.
/// </remarks>
public sealed class FileDisciplineTests
{
    private const int HardLimit = 500;
    private const int SoftLimit = 300;

    private static readonly string[] BannedNames =
    [
        "Utils.cs", "Util.cs", "Helpers.cs", "Helper.cs",
        "Common.cs", "Misc.cs", "Shared.cs", "Extensions.cs",
    ];

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(TestPaths.RepositoryRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    /// <summary>
    /// Past the hard limit, split by responsibility -- never by line count.
    /// </summary>
    [Fact]
    public void NoSourceFileExceedsTheHardLimit()
    {
        var offenders = SourceFiles()
            .Select(path => (Path: path, Lines: File.ReadAllLines(path).Length))
            .Where(f => f.Lines > HardLimit)
            .Select(f => $"{Path.GetFileName(f.Path)}: {f.Lines} lines")
            .ToList();

        Assert.True(offenders.Count == 0,
            $"files over {HardLimit} lines: {string.Join(", ", offenders)}. " +
            "Split by responsibility. A file whose name you cannot state in one noun is doing too much.");
    }

    /// <summary>
    /// A soft-limit breach is a prompt to look, not a failure. Reported so the
    /// pressure is visible before a file crosses the hard limit.
    /// </summary>
    [Fact]
    public void ReportsFilesApproachingTheLimit()
    {
        var approaching = SourceFiles()
            .Select(path => (Path: path, Lines: File.ReadAllLines(path).Length))
            .Where(f => f.Lines is > SoftLimit and <= HardLimit)
            .Select(f => $"{Path.GetFileName(f.Path)}: {f.Lines}")
            .ToList();

        Assert.True(true, string.Join(", ", approaching));
    }

    /// <summary>
    /// util.cs and helpers.cs are where unrelated code goes to hide.
    /// </summary>
    [Fact]
    public void NoCatchAllFilenames()
    {
        var offenders = SourceFiles()
            .Select(Path.GetFileName)
            .Where(name => BannedNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();

        Assert.True(offenders.Count == 0,
            $"banned filenames: {string.Join(", ", offenders)}. Name the file after the one concept it holds.");
    }

    /// <summary>
    /// The Dependency Rule, asserted from the outside. The compiler already enforces
    /// it through the project graph, but this fails loudly if someone adds a
    /// reference rather than leaving a reviewer to notice the csproj diff.
    /// </summary>
    [Fact]
    public void DomainReferencesNothing()
    {
        var csproj = Path.Combine(TestPaths.RepositoryRoot, "src", "Backstory.Domain", "Backstory.Domain.csproj");
        var contents = File.ReadAllText(csproj);

        Assert.DoesNotContain("ProjectReference", contents, StringComparison.Ordinal);
    }

    /// <summary>
    /// Principle IX. The corpus seam is a second factory, not an abstraction; if a
    /// second interface appears, it needs justifying rather than sliding in.
    /// </summary>
    [Fact]
    public void ProductionCodeDeclaresNoInterfaces()
    {
        var declarations = SourceFiles()
            .SelectMany(path => File.ReadAllLines(path).Select(line => (File: Path.GetFileName(path), Line: line)))
            .Where(x => x.Line.TrimStart().StartsWith("public interface", StringComparison.Ordinal)
                     || x.Line.TrimStart().StartsWith("internal interface", StringComparison.Ordinal))
            .Select(x => x.File)
            .ToList();

        Assert.True(declarations.Count == 0,
            $"interfaces declared in {string.Join(", ", declarations)}. " +
            "FR-018 and Principle IX forbid designing an abstraction before a second implementation exists to shape it.");
    }
}
