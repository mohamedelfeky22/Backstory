using System.Text.Json;
using System.Text.Json.Serialization;
using Backstory.Analysis;
using Backstory.Domain;
using Backstory.Parsing.Capture;
using Backstory.Resolution;

namespace Backstory.Tests;

/// <summary>The human-confirmed answer for one corpus sample.</summary>
public sealed record Expectation
{
    [JsonPropertyName("confirmedBy")] public string ConfirmedBy { get; init; } = "";
    [JsonPropertyName("errorType")] public string ErrorType { get; init; } = "";
    [JsonPropertyName("topUserFrame")] public TopFrame? TopUserFrame { get; init; }
    [JsonPropertyName("notes")] public string Notes { get; init; } = "";

    /// <summary>
    /// Optional exact counts of unresolved frames by reason, keyed by wire name.
    /// </summary>
    /// <remarks>
    /// Without this, a sample where nothing resolves cannot say <em>why</em> nothing
    /// resolved, and "refused to guess between two candidates" is indistinguishable
    /// from "never found the file". Those are opposite outcomes: the first is the
    /// behaviour FR-013 demands and the second would be a defect. The ambiguity
    /// sample exists to prove the first, so it has to be able to assert it.
    /// </remarks>
    [JsonPropertyName("unresolvedReasonCounts")]
    public Dictionary<string, int>? UnresolvedReasonCounts { get; init; }
}

/// <summary>
/// The frame SC-003 measures: the first frame that should resolve into the
/// developer's own code. Null means the correct answer is that nothing resolves.
/// </summary>
public sealed record TopFrame
{
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("line")] public int Line { get; init; }
    [JsonPropertyName("symbol")] public string Symbol { get; init; } = "";
}

[JsonSerializable(typeof(Expectation))]
internal sealed partial class ExpectationContext : JsonSerializerContext;

/// <summary>The SC-003 accuracy gate.</summary>
public sealed class CorpusTests
{
    private const string FakeRoot = "/project";
    private const int RequiredSamples = 30;
    private const double RequiredAccuracy = 0.95;

    public static TheoryData<string> SampleNames()
    {
        var data = new TheoryData<string>();
        foreach (var directory in Directory.GetDirectories(TestPaths.CorpusRoot).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(directory));
        }

        return data;
    }

    /// <summary>
    /// Each sample must resolve its top user frame to the file and line a human
    /// confirmed. Run through the production pipeline: the only substitution is the
    /// index, where a path manifest stands in for a filesystem walk through the same
    /// Lookup code.
    /// </summary>
    [Theory]
    [MemberData(nameof(SampleNames))]
    public void ResolvesTopUserFrame(string name)
    {
        var (frames, expectation) = RunSample(name);
        var top = frames.FirstOrDefault(f => f.Resolved);

        if (expectation.TopUserFrame is null)
        {
            Assert.True(top is null, $"expected nothing to resolve, got {top?.ResolvedPath}");
            return;
        }

        Assert.True(top is not null, $"expected {expectation.TopUserFrame.Path}:{expectation.TopUserFrame.Line}, nothing resolved");

        var relative = Path.GetRelativePath(FakeRoot, top!.ResolvedPath!).Replace('\\', '/');
        Assert.Equal(expectation.TopUserFrame.Path, relative);
        Assert.Equal(expectation.TopUserFrame.Line, top.Line);
    }

    /// <summary>
    /// The invariant that gives the output its honesty: each frame is either resolved
    /// or carries a reason, never neither and never both.
    /// </summary>
    [Theory]
    [MemberData(nameof(SampleNames))]
    public void AccountsForEveryFrame(string name)
    {
        var (frames, _) = RunSample(name);

        Assert.NotEmpty(frames);
        foreach (var frame in frames)
        {
            Assert.Null(frame.Validate());
        }
    }

    /// <summary>
    /// Where a sample states exact unresolved-reason counts, they must match. This is
    /// what lets a sample prove the resolver refused to choose rather than merely
    /// failed to find.
    /// </summary>
    [Theory]
    [MemberData(nameof(SampleNames))]
    public void ReportsTheExpectedUnresolvedReasons(string name)
    {
        var (frames, expectation) = RunSample(name);
        if (expectation.UnresolvedReasonCounts is not { Count: > 0 } expected)
        {
            return;
        }

        var actual = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            if (frame.UnresolvedReason is not { } reason)
            {
                continue;
            }

            var key = WireName(reason);
            actual[key] = actual.GetValueOrDefault(key) + 1;
        }

        foreach (var (reason, count) in expected)
        {
            Assert.True(
                actual.GetValueOrDefault(reason) == count,
                $"expected {count} frame(s) with reason '{reason}', got {actual.GetValueOrDefault(reason)}. "
                + $"Actual: {string.Join(", ", actual.Select(kv => $"{kv.Key}={kv.Value}"))}");
        }
    }

    private static string WireName(UnresolvedReason reason) => reason switch
    {
        UnresolvedReason.NoFileInfo => "no_file_info",
        UnresolvedReason.Ambiguous => "ambiguous",
        UnresolvedReason.NotInProject => "not_in_project",
        UnresolvedReason.FileUnreadable => "file_unreadable",
        _ => reason.ToString(),
    };

    /// <summary>
    /// The corpus size gate, kept separate so a thin corpus fails loudly rather than
    /// letting a handful of passing samples look like success. A gate that passes
    /// with six samples is not a gate.
    /// </summary>
    [Fact]
    public void CorpusIsLargeEnoughToMeanAnything()
    {
        var admissible = 0;

        foreach (var directory in Directory.GetDirectories(TestPaths.CorpusRoot))
        {
            var expectation = LoadExpectation(Path.GetFileName(directory));
            if (string.Equals(expectation.ConfirmedBy, "human", StringComparison.OrdinalIgnoreCase))
            {
                admissible++;
            }
        }

        Assert.True(
            admissible >= RequiredSamples,
            $"SC-003 NOT MET: corpus has {admissible} admissible samples, needs {RequiredSamples}. " +
            "Add real traces from production failures; synthetic samples are inadmissible. " +
            $"Accuracy across the {admissible} present samples is checked by ResolvesTopUserFrame.");
    }

    private static (IReadOnlyList<Frame> Frames, Expectation Expectation) RunSample(string name)
    {
        var directory = Path.Combine(TestPaths.CorpusRoot, name);

        var trace = File.ReadAllText(Path.Combine(directory, "trace.txt"));
        var manifest = FileIndex.ParseManifest(File.ReadAllText(Path.Combine(directory, "project.txt")));
        var expectation = LoadExpectation(name);

        var index = FileIndex.FromManifest(FakeRoot, manifest);
        var captured = Capturer.Capture(trace);

        // The production router, not a copy of it. See CaptureRouter.
        var frames = CaptureRouter.Parse(captured).Frames;

        return (FrameResolver.Resolve(index, frames), expectation);
    }

    private static Expectation LoadExpectation(string name)
    {
        var json = File.ReadAllText(Path.Combine(TestPaths.CorpusRoot, name, "expected.json"));
        return JsonSerializer.Deserialize(json, ExpectationContext.Default.Expectation)
            ?? throw new InvalidOperationException($"could not read expectation for {name}");
    }
}
