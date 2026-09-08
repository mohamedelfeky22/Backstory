using System.Text.Json;
using Backstory.Analysis;
using Backstory.Domain;

namespace Backstory.Tests;

/// <summary>
/// The JSON document is a contract with the corpus runner, so its shape is asserted
/// rather than assumed.
/// </summary>
/// <remarks>
/// These exist because a global WhenWritingNull setting once dropped four
/// schema-required fields from unresolved frames. Nothing caught it: every field was
/// present on the resolved frames anyone happened to look at, and an unresolved frame
/// silently lost the very field that explains why it did not resolve.
/// </remarks>
public sealed class JsonContractTests : IDisposable
{
    /// <summary>A fixed instant, so tests are not at the mercy of the clock.</summary>
    private static readonly DateTimeOffset TestClock = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] RequiredFrameFields =
    [
        "ordinal", "raw", "symbol", "raw_symbol",
        "file_ref", "line", "resolved_path", "is_user_code", "unresolved_reason",
    ];

    private static readonly string[] RequiredRootFields =
    [
        "schema_version", "project", "kind", "frames",
        "windows", "redaction", "notices", "resolved_count",
    ];

    private const string MixedTrace = """
        System.NullReferenceException: boom
           at App.OrderService.Go(Order o) in C:/build/src/OrderService.cs:line 3
           at System.Linq.Enumerable.First[T](IEnumerable`1 source)
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "backstory-json-" + Guid.NewGuid().ToString("N"));

    public JsonContractTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(
            Path.Combine(_root, "src", "OrderService.cs"),
            "class OrderService\n{\n    void Go() { }\n}\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// Serialises a trace with one frame that resolves and one that cannot, so both
    /// branches of the frame invariant appear in a single document.
    /// </summary>
    private JsonElement Serialise(string input)
    {
        var result = AnalysisPipeline.Run(new AnalysisOptions
        {
            ProjectRoot = _root,
            Input = input,
            Context = 2,
            Now = TestClock,
            IncludeMemory = false,
        });

        var json = JsonSerializer.Serialize(result, AnalysisJsonContext.Default.AnalysisResult);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void RootCarriesEveryRequiredField()
    {
        var root = Serialise(MixedTrace);

        foreach (var field in RequiredRootFields)
        {
            Assert.True(root.TryGetProperty(field, out _), $"root is missing required field {field}");
        }
    }

    /// <summary>
    /// The regression that prompted this file. An unresolved frame must carry
    /// file_ref, line, resolved_path and unresolved_reason as explicit nulls rather
    /// than omitting them.
    /// </summary>
    [Fact]
    public void EveryFrameCarriesEveryRequiredFieldIncludingNulls()
    {
        var frames = Serialise(MixedTrace).GetProperty("frames").EnumerateArray().ToList();

        Assert.True(frames.Count >= 2, "need a resolved and an unresolved frame to cover both branches");

        foreach (var frame in frames)
        {
            foreach (var field in RequiredFrameFields)
            {
                Assert.True(
                    frame.TryGetProperty(field, out _),
                    $"frame {frame.GetProperty("ordinal")} is missing required field {field}");
            }
        }
    }

    /// <summary>
    /// The invariant asserted on the wire rather than only in memory: exactly one of
    /// resolved_path and unresolved_reason is non-null on every frame.
    /// </summary>
    [Fact]
    public void FrameInvariantHoldsOnTheWire()
    {
        foreach (var frame in Serialise(MixedTrace).GetProperty("frames").EnumerateArray())
        {
            var hasPath = frame.GetProperty("resolved_path").ValueKind != JsonValueKind.Null;
            var hasReason = frame.GetProperty("unresolved_reason").ValueKind != JsonValueKind.Null;

            Assert.True(
                hasPath != hasReason,
                $"frame {frame.GetProperty("ordinal")} sets both or neither of resolved_path and unresolved_reason");

            Assert.Equal(hasPath, frame.GetProperty("is_user_code").GetBoolean());
        }
    }

    /// <summary>
    /// Nulls are kept for required fields, but the two the schema marks optional may
    /// still be omitted.
    /// </summary>
    [Fact]
    public void OptionalFieldsMayBeOmitted()
    {
        var root = Serialise("no stack trace here at all");

        Assert.False(root.TryGetProperty("error", out _));
    }

    /// <summary>
    /// Project metadata is required even when detection found nothing, so a consumer
    /// can tell "not detected" from "field absent".
    /// </summary>
    [Fact]
    public void ProjectMetadataIsPresentEvenWhenUndetected()
    {
        var project = Serialise(MixedTrace).GetProperty("project");

        foreach (var field in new[] { "root", "is_git_working_tree", "detected_language", "build_system", "indexed_file_count" })
        {
            Assert.True(project.TryGetProperty(field, out _), $"project is missing required field {field}");
        }
    }
}
