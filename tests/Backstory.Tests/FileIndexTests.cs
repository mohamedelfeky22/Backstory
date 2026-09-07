using Backstory.Resolution;

namespace Backstory.Tests;

/// <summary>
/// The path index is the technical core: everything downstream of resolution
/// depends on it behaving exactly as specified.
/// </summary>
public sealed class FileIndexTests
{
    private static FileIndex Sample() => FileIndex.FromManifest("/project",
    [
        "src/Services/OrderService.cs",
        "src/Controllers/OrderController.cs",
        "src/Program.cs",
        "tests/Program.cs",
    ]);

    [Theory]
    // A path recorded on a build agent, resolved against a local checkout by the
    // longest shared trailing run. This is what makes CI traces usable at all.
    [InlineData(@"C:\build\agent\_work\src\Services\OrderService.cs", "src/Services/OrderService.cs")]
    // Forward slashes from a Linux build of the same project.
    [InlineData("/home/runner/work/src/Services/OrderService.cs", "src/Services/OrderService.cs")]
    // Casing differs; Windows paths are case-insensitive.
    [InlineData(@"C:\Build\SRC\services\orderservice.cs", "src/Services/OrderService.cs")]
    // One more shared segment is what separates the two Program.cs files.
    [InlineData(@"D:\x\tests\Program.cs", "tests/Program.cs")]
    public void ResolvesAcrossBuildPaths(string reference, string expected)
    {
        var (path, outcome) = Sample().Lookup(reference);

        Assert.Equal(LookupOutcome.Found, outcome);
        Assert.Equal(expected, path);
    }

    /// <summary>
    /// The highest-stakes behaviour in the codebase. Two files named Program.cs match
    /// a bare filename equally well, and picking one would send the developer - and
    /// later the agent - to source that never ran.
    /// </summary>
    [Fact]
    public void RefusesToGuessBetweenTiedCandidates()
    {
        var (path, outcome) = Sample().Lookup(@"D:\somewhere\Program.cs");

        Assert.Equal(LookupOutcome.Ambiguous, outcome);
        Assert.Equal(string.Empty, path);
    }

    [Fact]
    public void ReportsFramesOutsideTheProject()
    {
        var (_, outcome) = Sample().Lookup(@"C:\framework\Widget.cs");

        Assert.Equal(LookupOutcome.NotFound, outcome);
    }

    [Fact]
    public void ManifestIgnoresBlanksAndComments()
    {
        var paths = FileIndex.ParseManifest("# a comment\n\nsrc/A.cs\n   \nsrc/B.cs\n");

        Assert.Equal(["src/A.cs", "src/B.cs"], paths);
    }
}
