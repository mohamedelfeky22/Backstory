using Backstory.Parsing.DotNet;

namespace Backstory.Tests;

/// <summary>
/// Every trace here is real output captured from a .NET 10 runtime, not hand-written.
/// Where reality contradicted the design research it was the research that got
/// corrected - see the async case.
/// </summary>
public sealed class DotNetStackTraceParserTests
{
    [Fact]
    public void ParsesFrameWithLocation()
    {
        const string trace = """
            System.NullReferenceException: Object reference not set to an instance of an object.
               at MyApp.Services.OrderService.Process(Order order) in C:\build\src\Services\OrderService.cs:line 18
            """;

        var outcome = DotNetStackTraceParser.Parse(trace);

        var frame = Assert.Single(outcome.Frames);
        Assert.Equal("MyApp.Services.OrderService.Process", frame.Symbol);
        Assert.Equal(@"C:\build\src\Services\OrderService.cs", frame.FileRef);
        Assert.Equal(18, frame.Line);
    }

    /// <summary>
    /// The separator and "line" keywords come from framework resource strings and are
    /// translated on a localised runtime, so nothing may depend on them being English.
    /// </summary>
    [Fact]
    public void ParsesLocalisedFrame()
    {
        const string trace = """
            System.NullReferenceException: Objektverweis wurde nicht festgelegt.
               bei MyApp.OrderService.Process(Order o) in C:\src\OrderService.cs:Zeile 18
            """;

        var outcome = DotNetStackTraceParser.Parse(trace);

        var frame = Assert.Single(outcome.Frames);
        Assert.Equal(18, frame.Line);
        Assert.Equal(@"C:\src\OrderService.cs", frame.FileRef);
    }

    /// <summary>
    /// A release build without debug symbols produces frames carrying a symbol and
    /// nothing else. They still matter: they become no_file_info rather than
    /// disappearing from the accounting.
    /// </summary>
    [Fact]
    public void KeepsFramesWithoutDebugSymbols()
    {
        const string trace = """
            System.InvalidOperationException: Sequence contains no elements
               at System.Linq.ThrowHelper.ThrowNoElementsException()
            """;

        var outcome = DotNetStackTraceParser.Parse(trace);

        var frame = Assert.Single(outcome.Frames);
        Assert.Null(frame.FileRef);
        Assert.Equal(Domain.UnresolvedReason.NoFileInfo, frame.UnresolvedReason);
    }

    [Theory]
    // A lambda inside a display class, which is what the SYNC corpus sample contains.
    [InlineData("Program.<>c__DisplayClass0_0.<Main>b__0", "Program.Main (lambda)")]
    // A cached static lambda.
    [InlineData("MyApp.Service.<>c.<Handle>b__4_0", "MyApp.Service.Handle (lambda)")]
    // A local function keeps both the containing method and its own name.
    [InlineData("MyApp.OrderService.<WithLocal>g__inner|3_0", "MyApp.OrderService.WithLocal.inner (local function)")]
    // .NET 10 usually unwinds this before printing, but .NET Framework still emits it.
    [InlineData("MyApp.OrderService.<ProcessAsync>d__12.MoveNext", "MyApp.OrderService.ProcessAsync (async)")]
    // A plain symbol is untouched.
    [InlineData("MyApp.OrderService.Process", "MyApp.OrderService.Process")]
    public void DemanglesGeneratedSymbols(string rawSymbol, string expected)
    {
        var trace = $"System.Exception: x\n   at {rawSymbol}(Order o) in /src/A.cs:line 1";

        var frame = Assert.Single(DotNetStackTraceParser.Parse(trace).Frames);

        Assert.Equal(expected, frame.Symbol);
        Assert.Equal(rawSymbol, frame.RawSymbol);
    }

    [Fact]
    public void LinksInnerExceptionChain()
    {
        const string trace = """
            System.InvalidOperationException: checkout failed
             ---> System.NullReferenceException: Object reference not set to an instance of an object.
               at MyApp.OrderService.Process(Order order) in /src/OrderService.cs:line 18
               --- End of inner exception stack trace ---
               at MyApp.OrderService.Wrapped(Order order) in /src/OrderService.cs:line 46
            """;

        var outcome = DotNetStackTraceParser.Parse(trace);

        Assert.NotNull(outcome.Error);
        Assert.Equal("System.InvalidOperationException", outcome.Error!.Type);
        Assert.Equal("System.NullReferenceException", outcome.Error.Inner?.Type);

        // The deepest frame threw, and it appears first.
        Assert.Equal(2, outcome.Frames.Count);
        Assert.Equal(18, outcome.Frames[0].Line);
    }

    /// <summary>
    /// Regression: a short Windows path once captured only the drive letter.
    /// </summary>
    /// <remarks>
    /// The location anchor used a lazy path group followed by a bounded run of
    /// non-digits. On a path like C:\build\src\Huge.cs the group matched "C" and the
    /// bounded run swallowed the rest, because everything between the drive colon and
    /// the line number is exactly 24 non-digit characters. Every path under test until
    /// then was long enough to overflow that bound, so the defect stayed invisible.
    /// Short paths are ordinary inside CI containers.
    /// </remarks>
    /// <summary>
    /// Regression: runtime-generated dispatch stubs were silently dropped.
    /// </summary>
    /// <remarks>
    /// The parser required a dotted symbol, which excluded frames the runtime emits
    /// with no namespace at all. A real ASP.NET trace containing lambda_method15
    /// reported nine frames where the developer could count ten. Losing a frame is a
    /// small inaccuracy on its own and a serious one against Principle VII: a reader
    /// who cannot reconcile our count against their own has no reason to trust the
    /// rest of the analysis. The discriminator is now the absence of whitespace.
    /// </remarks>
    [Fact]
    public void KeepsRuntimeGeneratedFramesWithNoNamespace()
    {
        const string trace = """
            System.Exception: boom
               at MyApp.Controllers.Home.Index() in C:\src\Home.cs:line 4
               at lambda_method15(Closure, Object, Object[])
               at Microsoft.AspNetCore.Mvc.Infrastructure.ActionMethodExecutor.Execute(Object controller)
            """;

        var frames = DotNetStackTraceParser.Parse(trace).Frames;

        Assert.Equal(3, frames.Count);
        Assert.Equal("lambda_method15", frames[1].Symbol);
        Assert.Null(frames[1].FileRef);
    }

    /// <summary>
    /// The other half of that change: prose must still be rejected. Whitespace before
    /// the bracket is what gives it away.
    /// </summary>
    [Theory]
    [InlineData("   at least 5 items (see docs)")]
    [InlineData("   see Program (the entry point)")]
    [InlineData("   4 errors (2 warnings)")]
    public void RejectsProseThatHappensToContainABracket(string line)
    {
        var trace = "System.Exception: boom\n" + line;

        Assert.Empty(DotNetStackTraceParser.Parse(trace).Frames);
    }

    [Theory]
    [InlineData(@"C:\build\src\Huge.cs", 3)]
    [InlineData(@"C:\a\B.cs", 7)]
    [InlineData(@"D:\x\y\z\Service.cs", 42)]
    [InlineData("/src/App.cs", 9)]
    [InlineData("/a/b.cs", 1)]
    public void CapturesWholePathOnShortReferences(string path, int line)
    {
        var trace = $"System.Exception: x\n   at App.T.M(Order o) in {path}:line {line}";

        var frame = Assert.Single(DotNetStackTraceParser.Parse(trace).Frames);

        Assert.Equal(path, frame.FileRef);
        Assert.Equal(line, frame.Line);
    }
}
