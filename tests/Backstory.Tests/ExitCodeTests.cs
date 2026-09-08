using Backstory.Cli;

namespace Backstory.Tests;

/// <summary>The command's exit codes, which are a contract and were untested.</summary>
/// <remarks>
/// `contracts/cli.md` fixes three codes and says they "may not change without a schema
/// version bump": 0 when something resolved, 1 when the run was correct and nothing
/// resolved (FR-021, SC-008), 2 for usage and I/O failure. They are what a script,
/// a pre-commit hook or a CI step branches on, and they are the only part of the output
/// a machine reads without parsing.
/// <para>
/// Nothing exercised them. `Program` has been visible to this assembly since Week 1 and no
/// test called it, so the distinction between "nothing resolved" and "you used it wrong" —
/// the distinction the contract calls deliberate — rested entirely on review.
/// </para>
/// <para>
/// Every case passes <c>--no-memory</c>. `Main` otherwise records into the developer's own
/// case store, which is the hazard <see cref="StoreIsolationTests"/> exists to prevent and
/// would have been reintroduced here, through the one entry point that reads its own
/// defaults.
/// </para>
/// </remarks>
public sealed class ExitCodeTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "backstory-exit-" + Guid.NewGuid().ToString("N"));

    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _error = Console.Error;
    private readonly TextReader _in = Console.In;

    public ExitCodeTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));

        File.WriteAllText(Path.Combine(_root, "Sample.csproj"), "<Project />");
        File.WriteAllText(
            Path.Combine(_root, "src", "OrderService.cs"),
            "class OrderService\n{\n    string Find(int id) => null!;\n}\n");

        // Main writes to the console; a test run should not.
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);

        // And it READS the console when no --input is given and stdin is redirected, which
        // under `dotnet test` it always is. Without a reader that ends, `analyze` with no
        // input blocks on ReadToEnd forever rather than reporting a usage error — the first
        // run of this class hung for ten minutes on exactly that.
        Console.SetIn(new StringReader(string.Empty));
    }

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_error);
        Console.SetIn(_in);

        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    /// <summary>Runs the command exactly as a shell would, with memory off.</summary>
    private int Run(params string[] args) => Program.Main([.. args, "--no-memory"]);

    private string Trace(string file) =>
        WriteInput($"System.InvalidOperationException: Order 4417 not found\n"
                 + $"   at Sample.Orders.OrderService.Find(Int32 id) in /build/src/{file}:line 3\n");

    private string WriteInput(string text)
    {
        var path = Path.Combine(_root, "input-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>0 — at least one frame resolved into the project.</summary>
    [Fact]
    public void ResolvingSomethingExitsZero()
    {
        var code = Run("analyze", "--input", Trace("OrderService.cs"), "--project", _root);

        Assert.Equal(0, code);
    }

    /// <summary>
    /// <b>1 — the run was correct and nothing resolved.</b>
    /// </summary>
    /// <remarks>
    /// FR-021 and SC-008. This is the code that makes Backstory usable in a script: it
    /// separates "I looked and found nothing of yours" from "you gave me something I could
    /// not use", and a script that treated both as failure would be unable to tell a clean
    /// miss from a broken invocation.
    /// </remarks>
    [Fact]
    public void ResolvingNothingExitsOneRatherThanZero()
    {
        var code = Run("analyze", "--input", Trace("NotInThisProject.cs"), "--project", _root);

        Assert.Equal(1, code);
    }

    /// <summary>A trace with no frames at all is still a correct run that found nothing.</summary>
    [Fact]
    public void TextThatIsNotATraceExitsOne()
    {
        var prose = WriteInput("the build seemed fine yesterday and now the tests are red\n");

        Assert.Equal(1, Run("analyze", "--input", prose, "--project", _root));
    }

    /// <summary>2 — the invocation itself was wrong.</summary>
    [Theory]
    [InlineData("no-such-verb")]
    [InlineData("analyze")]
    public void AUsageErrorExitsTwo(string verb)
    {
        // "analyze" alone has no input and no project: usage, not a failed analysis.
        Assert.Equal(2, Run(verb));
    }

    /// <summary>A project root that cannot be used is a usage error, not an empty result.</summary>
    /// <remarks>
    /// The distinction matters to a script: exit 1 says the code is clean, exit 2 says the
    /// question was malformed. Reporting a missing directory as "nothing resolved" would be
    /// a silent pass.
    /// </remarks>
    [Fact]
    public void AnUnusableProjectRootExitsTwo()
    {
        var code = Run("analyze",
            "--input", Trace("OrderService.cs"),
            "--project", Path.Combine(_root, "not-here"));

        Assert.Equal(2, code);
    }

    /// <summary>An unreadable input file is a usage error too.</summary>
    [Fact]
    public void AMissingInputFileExitsTwo()
    {
        var code = Run("analyze",
            "--input", Path.Combine(_root, "no-such-input.txt"),
            "--project", _root);

        Assert.Equal(2, code);
    }

    /// <summary>The three codes are distinct, which is the whole point of having three.</summary>
    [Fact]
    public void TheThreeOutcomesAreDistinguishable()
    {
        var resolved = Run("analyze", "--input", Trace("OrderService.cs"), "--project", _root);
        var nothing = Run("analyze", "--input", Trace("Elsewhere.cs"), "--project", _root);
        var usage = Run("analyze");

        Assert.Equal(3, new[] { resolved, nothing, usage }.Distinct().Count());
    }

    /// <summary>The codes the contract documents are the codes the program returns.</summary>
    /// <remarks>
    /// Read from `contracts/cli.md` rather than restated here, for the reason
    /// <see cref="StoreSchemaContractTests"/> gives: a contract nothing reads is a contract
    /// that drifts.
    /// </remarks>
    [Fact]
    public void TheContractDocumentsTheCodesTheProgramUses()
    {
        var contract = File.ReadAllText(Path.Combine(
            TestPaths.RepositoryRoot,
            "specs", "001-stack-trace-resolution", "contracts", "cli.md"));

        Assert.Contains("| `0` |", contract, StringComparison.Ordinal);
        Assert.Contains("| `1` |", contract, StringComparison.Ordinal);
        Assert.Contains("| `2` |", contract, StringComparison.Ordinal);
        Assert.Contains("FR-021", contract, StringComparison.Ordinal);
    }
}
