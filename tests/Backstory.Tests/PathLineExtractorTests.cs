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

    /// <summary>
    /// Regression: a path must stop at an opening bracket.
    /// </summary>
    /// <remarks>
    /// Brackets were once allowed inside a path, which stayed invisible until a JVM
    /// frame arrived. In "at com.example.auth.AuthManager.validateUser(AuthManager.java:65)"
    /// the path ran backwards through the bracket and captured the method name too,
    /// producing a reference that matches nothing.
    /// </remarks>
    [Theory]
    [InlineData("    at com.example.auth.AuthManager.validateUser(AuthManager.java:65)", "AuthManager.java", 65)]
    [InlineData("    at UserService.getUserData (/app/src/services/UserService.js:45:32)", "/app/src/services/UserService.js", 45)]
    [InlineData("#0 /var/www/html/src/Database/Connection.php(42): PDO->query('SELECT')", "/var/www/html/src/Database/Connection.php", 42)]
    public void PathStopsAtABracket(string line, string expectedPath, int expectedLine)
    {
        var frame = Assert.Single(PathLineExtractor.Extract(line));

        Assert.Equal(expectedPath, frame.FileRef);
        Assert.Equal(expectedLine, frame.Line);
    }

    /// <summary>
    /// Go splits a frame across two lines, putting the location on its own indented
    /// line with a program-counter offset after it. Nothing about that needs special
    /// handling, and this pins that it stays true.
    /// </summary>
    [Fact]
    public void ReadsGoLocationLines()
    {
        const string trace = """
            github.com/example/api/handlers.ProcessItems(0xc0000a6000, 0x2, 0x2)
                    /app/cmd/api/handlers/items.go:34 +0x1a6
            """;

        var frame = Assert.Single(PathLineExtractor.Extract(trace));

        Assert.Equal("/app/cmd/api/handlers/items.go", frame.FileRef);
        Assert.Equal(34, frame.Line);
    }

    /// <summary>
    /// Ruby puts a second colon after the line number. The match must end at the
    /// digits rather than running on into the method name.
    /// </summary>
    [Fact]
    public void ReadsRubyLocationsWithATrailingMethod()
    {
        var frame = Assert.Single(PathLineExtractor.Extract("  /app/app/models/order.rb:45:in `process_payment'"));

        Assert.Equal("/app/app/models/order.rb", frame.FileRef);
        Assert.Equal(45, frame.Line);
    }
}
