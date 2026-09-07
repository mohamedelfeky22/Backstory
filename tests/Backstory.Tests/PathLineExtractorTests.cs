using Backstory.Parsing.Generic;

namespace Backstory.Tests;

/// <summary>Covers FR-017 across the shapes real toolchains emit.</summary>
public sealed class PathLineExtractorTests
{
    [Theory]
    [InlineData("src/app.js:42:8: error: unexpected token", "src/app.js", 42)]
    [InlineData(@"src\App.vue(17,3): error CS1002: ; expected", @"src\App.vue", 17)]
    [InlineData(@"C:\proj\src\Main.py:88: IndentationError", @"C:\proj\src\Main.py", 88)]
    [InlineData("/home/u/main.py:12: SyntaxError", "/home/u/main.py", 12)]
    public void ExtractsPathAndLine(string input, string expectedPath, int expectedLine)
    {
        var frame = Assert.Single(PathLineExtractor.Extract(input));

        Assert.Equal(expectedPath, frame.FileRef);
        Assert.Equal(expectedLine, frame.Line);
    }

    /// <summary>
    /// Build output repeats the same location on many lines. Twenty identical frames
    /// would bury the answer rather than reveal it.
    /// </summary>
    [Fact]
    public void CollapsesDuplicateReferences()
    {
        var frames = PathLineExtractor.Extract("a/b.go:3: x\na/b.go:3: x\na/b.go:3: x");

        Assert.Single(frames);
    }

    [Fact]
    public void ReturnsNothingWhenThereAreNoReferences()
    {
        Assert.Empty(PathLineExtractor.Extract("everything is fine"));
    }
}
