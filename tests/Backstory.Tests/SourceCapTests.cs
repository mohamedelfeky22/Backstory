using Backstory.Analysis;
using Backstory.Domain;
using Backstory.Resolution;

namespace Backstory.Tests;

/// <summary>
/// Covers FR-027 for the file-size cap, and the distinction that cap turns on.
/// </summary>
/// <remarks>
/// An oversize file is not an unreadable one. The path and line resolved perfectly
/// well and remain useful; only the source window is withheld. Reporting it as
/// file_unreadable told the developer the file could not be opened, which was
/// simply untrue, and withholding the window without saying so is the silent
/// truncation Principle VII forbids.
/// </remarks>
public sealed class SourceCapTests : IDisposable
{
    /// <summary>A fixed instant, so tests are not at the mercy of the clock.</summary>
    private static readonly DateTimeOffset TestClock = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "backstory-cap-" + Guid.NewGuid().ToString("N"));

    public SourceCapTests() => Directory.CreateDirectory(Path.Combine(_root, "src"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    public static TheoryData<bool> Sizes() => new() { true, false };

    [Fact]
    public void OversizeFileKeepsTheFrameResolvedAndSaysWhy()
    {
        var path = Path.Combine(_root, "src", "Huge.cs");
        WriteFileLargerThanCap(path);

        var result = AnalysisPipeline.Run(new AnalysisOptions
        {
            ProjectRoot = _root,
            Input = $"System.Exception: boom\n   at App.Huge.Go(Order o) in C:\\build\\src\\Huge.cs:line 3",
            Context = 3,
            Now = TestClock,
            IncludeMemory = false,
        });

        // Resolved: we know exactly where it is, and that is worth telling the user.
        Assert.Equal(1, result.ResolvedCount);
        Assert.Null(result.Frames[0].UnresolvedReason);

        // No window, but the reason is stated rather than left as a silent hole.
        Assert.Empty(result.Windows);
        Assert.Contains(result.Notices, n => n.Cap == CapKind.FileSize);
    }

    [Fact]
    public void MissingFileIsReportedAsUnreadableNotAsOversize()
    {
        // Indexed, then removed before the window read -- the one case that really
        // is file_unreadable.
        var path = Path.Combine(_root, "src", "Gone.cs");
        File.WriteAllText(path, "class Gone { }\n");

        var index = FileIndex.Create(_root);
        File.Delete(path);

        var frame = new Frame
        {
            Ordinal = 0,
            Raw = "at App.Gone.Go()",
            Symbol = "App.Gone.Go",
            RawSymbol = "App.Gone.Go",
            FileRef = "src/Gone.cs",
            Line = 1,
        }.AsUnresolved(UnresolvedReason.NoFileInfo);

        var resolved = FrameResolver.Resolve(index, [frame])[0];
        var (window, outcome) = SourceReader.TryRead(resolved.ResolvedPath!, 1, 3);

        Assert.Null(window);
        Assert.Equal(SourceReadOutcome.Unreadable, outcome);
    }

    [Fact]
    public void NormalFileReadsCleanly()
    {
        var path = Path.Combine(_root, "src", "Small.cs");
        File.WriteAllText(path, "line one\nline two\nline three\n");

        var (window, outcome) = SourceReader.TryRead(path, 2, 1);

        Assert.Equal(SourceReadOutcome.Read, outcome);
        Assert.NotNull(window);
        Assert.Equal(2, window!.FocusLine);
    }

    private static void WriteFileLargerThanCap(string path)
    {
        var line = new string('x', 1024) + Environment.NewLine;
        var repetitions = (int)(Limits.FileSizeBytes / 1024) + 16;

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        var bytes = System.Text.Encoding.UTF8.GetBytes(line);
        for (var i = 0; i < repetitions; i++)
        {
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
