using System.Xml.Linq;

namespace Backstory.Tests;

/// <summary>What a user actually downloads, and what happens when they run it.</summary>
/// <remarks>
/// None of this is reachable from a unit test in the usual way: the shape of a published
/// folder is decided by MSBuild, and the failure that matters most — a missing native
/// library — cannot be simulated in a process that has already loaded it. So these read
/// the build files and the source, in the manner of <c>BanNarrowingTests</c>, and the
/// justification is the same: a guarantee no test can see is one that can be removed
/// without anything noticing.
/// <para>
/// Every assertion here was written after watching the thing it prevents actually happen
/// on this machine.
/// </para>
/// </remarks>
public sealed class PackagingTests
{
    private static string CliProject => Path.Combine(
        TestPaths.RepositoryRoot, "src", "Backstory.Cli", "Backstory.Cli.csproj");

    private static string Manifest => Path.Combine(
        TestPaths.RepositoryRoot, "src", "Backstory.Cli", "app.manifest");

    private static XDocument Project() => XDocument.Load(CliProject);

    private static string? Property(string name) => Project()
        .Descendants()
        .Where(e => e.Name.LocalName == name)
        .Select(e => e.Value)
        .FirstOrDefault();

    /// <summary>
    /// <b>Backstory never asks for elevation.</b>
    /// </summary>
    /// <remarks>
    /// It reads source, queries Git read-only and listens on 127.0.0.1 — none of which
    /// needs an administrator, and http.sys grants a standard user a specific address
    /// literal without a URL reservation. A manifest asking for more would be both a lie
    /// about what the program does and a UAC prompt on every run.
    /// </remarks>
    [Fact]
    public void TheManifestAsksForNoPrivilegeItDoesNotNeed()
    {
        Assert.True(File.Exists(Manifest), "the application manifest is missing.");

        var manifest = XDocument.Load(Manifest);

        var level = manifest.Descendants()
            .Single(e => e.Name.LocalName == "requestedExecutionLevel")
            .Attribute("level")?.Value;

        Assert.Equal("asInvoker", level);

        var text = File.ReadAllText(Manifest);
        Assert.DoesNotContain("requireAdministrator", text, StringComparison.Ordinal);
        Assert.DoesNotContain("highestAvailable", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Long paths, because the paths are not Backstory's to choose.
    /// </summary>
    /// <remarks>
    /// It resolves whatever a stack trace names, in a repository somebody else laid out.
    /// A nested build output or a deep dependency tree passes 260 characters routinely,
    /// and without this the frame reports that the file could not be read — about a file
    /// that is sitting right there.
    /// </remarks>
    [Fact]
    public void TheManifestDeclaresLongPathAwareness()
    {
        var manifest = XDocument.Load(Manifest);

        var longPath = manifest.Descendants()
            .SingleOrDefault(e => e.Name.LocalName == "longPathAware")?.Value;

        Assert.Equal("true", longPath);
    }

    /// <summary>The executable says what it is, in the places Windows looks.</summary>
    /// <remarks>
    /// A binary with a blank publisher and no version is one a cautious person deletes,
    /// and it is what a SmartScreen prompt would have to describe. This is not a
    /// substitute for a signature and does not pretend to be; it is the part that costs
    /// nothing.
    /// </remarks>
    [Theory]
    [InlineData("Product")]
    [InlineData("Company")]
    [InlineData("Description")]
    [InlineData("Copyright")]
    [InlineData("Version")]
    [InlineData("FileVersion")]
    public void TheExecutableCarriesItsIdentity(string property)
    {
        var value = Property(property);

        Assert.False(string.IsNullOrWhiteSpace(value),
            $"{property} is not set, so Windows shows a blank field for it.");
    }

    /// <summary>Debug symbols are not part of a download.</summary>
    /// <remarks>
    /// <c>StripSymbols</c> moves the native symbols out of the executable, which is right,
    /// and the SDK then copies the resulting 30 MB <c>backstory.pdb</c> next to it, which
    /// is not: five sixths of the download, useful only to somebody debugging the
    /// compiler, and the managed PDBs beside it carry the build machine's absolute source
    /// paths.
    /// </remarks>
    [Fact]
    public void ThePublishOutputShipsNoDebugSymbols()
    {
        Assert.Equal("false", Property("CopyOutputSymbolsToPublishDirectory"));
        Assert.Equal("none", Property("DebugType"));
        Assert.Equal("none", Property("AllowedReferenceRelatedFileExtensions"));
    }

    /// <summary>
    /// <b>A missing native SQLite library costs the history and nothing else.</b>
    /// </summary>
    /// <remarks>
    /// Under Native AOT, SQLite is a file beside the executable rather than something the
    /// runtime carries. A developer who copied <c>backstory.exe</c> on its own — which the
    /// documentation invited, by calling this one binary — got an unhandled
    /// <c>TypeInitializationException</c>, a stack trace printed by the product that
    /// exists to read stack traces, and exit code 127 with nothing analysed.
    /// <para>
    /// The analysis does not need the store: frames, source, Git evidence and ranking are
    /// all computed without it, and <c>memory_unavailable</c> is already a declared field
    /// of the document. The constructor has to catch it for that to be true, and this
    /// asserts the catch is still there — it cannot be reached from a test process that
    /// has already loaded the library successfully.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheStoreSurvivesAMissingNativeLibrary()
    {
        var source = File.ReadAllText(Path.Combine(
            TestPaths.RepositoryRoot, "src", "Backstory.Memory", "CaseStore.cs"));

        foreach (var failure in new[] { "TypeInitializationException", "DllNotFoundException", "BadImageFormatException" })
        {
            Assert.True(source.Contains(failure, StringComparison.Ordinal),
                $"CaseStore no longer handles {failure}, so a missing e_sqlite3 would crash the run "
                + "rather than costing only the history.");
        }
    }

    /// <summary>
    /// "Access is denied" and "that port is busy" are different answers.
    /// </summary>
    /// <remarks>
    /// Every <c>HttpListenerException</c> used to be read as a busy port, so a refusal
    /// from http.sys became "no free port between 7717 and 7726. Another copy of Backstory
    /// may already be running" — which sends a developer hunting for a process that does
    /// not exist. 183 is a conflicting registration; 5 is a permission Windows will not
    /// grant, and only one of those is fixed by trying the next port.
    /// </remarks>
    [Fact]
    public void TheHostTellsARefusedPortFromABusyOne()
    {
        var source = File.ReadAllText(Path.Combine(
            TestPaths.RepositoryRoot, "src", "Backstory.Ui", "LocalHost.cs"));

        Assert.Contains("PortInUse = 183", source, StringComparison.Ordinal);
        Assert.Contains("AccessDenied = 5", source, StringComparison.Ordinal);
        Assert.Contains("reservation or administrator rights", source, StringComparison.Ordinal);
    }

    /// <summary>The binding that needs no privilege is the binding the host uses.</summary>
    /// <remarks>
    /// Measured on Windows as a standard user: <c>http://127.0.0.1:port/</c> binds,
    /// <c>http://+:port/</c> and <c>http://*:port/</c> are both ERROR_ACCESS_DENIED. So the
    /// loopback binding Principle III requires for privacy is also the only form that
    /// keeps Backstory out of the elevation business — one decision, two reasons, and
    /// <see cref="LocalHostTests"/> asserts the binding itself.
    /// </remarks>
    [Fact]
    public void TheHostBindsTheFormThatNeedsNoReservation()
    {
        var source = File.ReadAllText(Path.Combine(
            TestPaths.RepositoryRoot, "src", "Backstory.Ui", "LocalHost.cs"));

        Assert.Contains("http://127.0.0.1:{port}/", source, StringComparison.Ordinal);

        foreach (var wildcard in new[] { "http://+:", "http://*:", "http://0.0.0.0:" })
        {
            Assert.DoesNotContain(wildcard, source, StringComparison.Ordinal);
        }
    }
}
