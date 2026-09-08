using System.Text.Json.Nodes;
using Backstory.Ui;
using Backstory.Ui.Handlers;

namespace Backstory.Tests;

/// <summary>The one endpoint that reaches outside the chosen project, and its bound.</summary>
/// <remarks>
/// `GET /api/browse` exists because a browser cannot hand a page an absolute filesystem
/// path, and FR-001 needs a project root. It lists directory names from anywhere on the
/// machine, which is deliberate — a developer's project can be anywhere — and is exactly
/// why the bound on <i>what it reports</i> has to be a test rather than a comment.
/// <para>
/// Names, and nothing else. No file contents, no sizes, no reading of anything. The
/// endpoint that can look anywhere is the one that must say least.
/// </para>
/// </remarks>
public sealed class BrowseHandlerTests : IDisposable
{
    private readonly BrowseHandler _handler = new();

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "backstory-browse-" + Guid.NewGuid().ToString("N"));

    public BrowseHandlerTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        Directory.CreateDirectory(Path.Combine(_root, "tests"));
        Directory.CreateDirectory(Path.Combine(_root, "a-project", ".git"));

        File.WriteAllText(Path.Combine(_root, "secrets.env"), "API_KEY=sk-not-a-real-key-0123456789");
        File.WriteAllText(Path.Combine(_root, "src", "Program.cs"), "class Program { }");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    private JsonNode Listing(string? path)
    {
        var response = _handler.List(path);
        Assert.Equal(200, response.Status);

        return JsonNode.Parse(response.Text)!;
    }

    [Fact]
    public void ItListsTheDirectoriesInAFolder()
    {
        var names = Listing(_root)["entries"]!.AsArray()
            .Select(e => e!["name"]!.GetValue<string>())
            .ToList();

        Assert.Contains("src", names);
        Assert.Contains("tests", names);
        Assert.Contains("a-project", names);
    }

    /// <summary>Never a file, and never what is inside one.</summary>
    /// <remarks>
    /// The chooser needs folders. A file name is already more than it needs, and a
    /// file's contents would be this endpoint reading a developer's secrets to draw a
    /// list — which is the failure the bound exists to make impossible.
    /// </remarks>
    [Fact]
    public void ItListsNoFilesAndNoFileContents()
    {
        var body = _handler.List(_root).Text;

        Assert.DoesNotContain("secrets.env", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Program.cs", body, StringComparison.Ordinal);
        Assert.DoesNotContain("API_KEY", body, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-not-a-real-key", body, StringComparison.Ordinal);
    }

    /// <summary>Names, paths and one hint. Nothing about size, time or permissions.</summary>
    [Fact]
    public void ItReportsOnlyTheThreeFieldsTheChooserNeeds()
    {
        foreach (var entry in Listing(_root)["entries"]!.AsArray())
        {
            Assert.Equal(
                new[] { "looks_like_project", "name", "path" },
                entry!.AsObject().Select(p => p.Key).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>The hint is a hint. Any folder can still be chosen.</summary>
    [Fact]
    public void AFolderThatLooksLikeAProjectIsMarkedButNothingIsFilteredOut()
    {
        var entries = Listing(_root)["entries"]!.AsArray();

        var project = entries.Single(e => e!["name"]!.GetValue<string>() == "a-project");
        var plain = entries.Single(e => e!["name"]!.GetValue<string>() == "tests");

        Assert.True(project!["looks_like_project"]!.GetValue<bool>());
        Assert.False(plain!["looks_like_project"]!.GetValue<bool>());
    }

    /// <summary>
    /// A traversal attempt lands somewhere real or nowhere, and reveals nothing either
    /// way.
    /// </summary>
    /// <remarks>
    /// This endpoint has no base directory to escape from — it takes an absolute path
    /// by design, which is the whole reason it exists. So the assertion is not "..
    /// is rejected" but the thing that actually matters: whatever path arrives, the
    /// answer is still directory names, and a path that is not a folder is a plain 404.
    /// </remarks>
    [Theory]
    [InlineData("../../../../../../etc/passwd")]
    [InlineData("src/../../../..")]
    [InlineData("\0")]
    [InlineData("")]
    [InlineData("   ")]
    public void ATraversalAttemptRevealsNothing(string path)
    {
        var response = _handler.List(path.Length == 0 || path.Trim().Length == 0 ? path : Path.Combine(_root, path));

        Assert.True(response.Status is 200 or 400 or 403 or 404);

        var body = response.Text;
        Assert.DoesNotContain("API_KEY", body, StringComparison.Ordinal);
        Assert.DoesNotContain("root:", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderThatIsNotThereIsAPlain404()
    {
        var response = _handler.List(Path.Combine(_root, "no-such-folder"));

        Assert.Equal(404, response.Status);
        Assert.Contains("no folder there", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void APathThatIsNotUsableIsRefusedWithASentence()
    {
        var response = _handler.List("\0not-a-path");

        Assert.Equal(400, response.Status);
        Assert.Contains("not a usable path", response.Text, StringComparison.Ordinal);
    }

    /// <summary>With no path, the drives — the top of the chooser.</summary>
    [Fact]
    public void WithNoPathItListsTheRoots()
    {
        var listing = Listing(null);

        Assert.Null(listing["path"]);
        Assert.Null(listing["parent"]);
        Assert.NotEmpty(listing["entries"]!.AsArray());
    }

    /// <summary>Every listing offers the way back up, so the chooser cannot dead-end.</summary>
    [Fact]
    public void ItOffersTheParentSoTheChooserCanClimb()
    {
        var listing = Listing(Path.Combine(_root, "src"));

        Assert.Equal(_root, listing["parent"]!.GetValue<string>());
        Assert.Equal(Path.Combine(_root, "src"), listing["path"]!.GetValue<string>());
    }

    /// <summary>
    /// An unreadable directory degrades rather than failing the request.
    /// </summary>
    /// <remarks>
    /// A system directory or a network share that went away is an ordinary situation,
    /// not a reason to break the screen a developer is in the middle of using. The
    /// answer is a refusal with a sentence, and the chooser stays on the same screen so
    /// another folder can be picked (FR-005).
    /// </remarks>
    [Fact]
    public void AnUnreadableFolderDegradesRatherThanThrowing()
    {
        // A path that exists as a file rather than a directory reaches the same place a
        // permission failure does, without needing an ACL the test cannot portably set.
        var asFile = Path.Combine(_root, "secrets.env");

        var response = _handler.List(asFile);

        Assert.Equal(404, response.Status);
        Assert.DoesNotContain("API_KEY", response.Text, StringComparison.Ordinal);
    }

    /// <summary>A huge directory cannot stall the screen.</summary>
    [Fact]
    public void AVeryLargeFolderIsCappedRatherThanRendered()
    {
        var crowded = Path.Combine(_root, "crowded");
        Directory.CreateDirectory(crowded);

        for (var i = 0; i < BrowseHandler.MaxEntries + 5; i++)
        {
            Directory.CreateDirectory(Path.Combine(crowded, i.ToString("D4")));
        }

        var entries = Listing(crowded)["entries"]!.AsArray();

        Assert.Equal(BrowseHandler.MaxEntries, entries.Count);
    }
}
