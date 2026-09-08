using Backstory.Domain;
using Backstory.Memory;

namespace Backstory.Tests;

/// <summary>Error signatures: when two errors count as the same error.</summary>
public sealed class SignatureTests
{
    private static ErrorSignature Of(string type, string message) =>
        SignatureCalculator.Compute(
            new CapturedError { Type = type, Message = message },
            CaptureKind.Exception);

    /// <summary>
    /// SC-009, the half that makes memory useful: two errors differing only in
    /// variable detail are the same error.
    /// </summary>
    [Theory]
    [InlineData("Order 4417 not found", "Order 9982 not found")]
    [InlineData("Timed out after 30s", "Timed out after 250s")]
    [InlineData("Key 'abc' missing", "Key 'xyz' missing")]
    [InlineData("Could not open C:\\build\\a.txt", "Could not open /home/ci/b.txt")]
    [InlineData("Failed at 2026-09-08T12:00:00Z", "Failed at 2025-01-02T03:04:05Z")]
    [InlineData("Handle 0xdeadbeef invalid", "Handle 0x1234 invalid")]
    [InlineData("User 3f2504e0-4f89-11d3-9a0c-0305e82c3301 gone",
                "User 550e8400-e29b-41d4-a716-446655440000 gone")]
    public void VariableDetailDoesNotChangeTheSignature(string first, string second)
    {
        Assert.Equal(
            Of("System.InvalidOperationException", first).Value,
            Of("System.InvalidOperationException", second).Value);
    }

    /// <summary>
    /// SC-009, the half that keeps memory honest.
    /// </summary>
    /// <remarks>
    /// Over-normalising is the worse failure of the two. Merging genuinely different
    /// errors shows a developer a prior resolution that has nothing to do with their
    /// problem — misleading them at the moment they are least able to check. Failing
    /// to recognise a repeat merely costs an opportunity.
    /// </remarks>
    [Theory]
    [InlineData("System.NullReferenceException", "System.InvalidOperationException", "same message")]
    [InlineData("System.Exception", "System.Exception", "different")]
    public void GenuinelyDifferentErrorsDoNotCollide(string firstType, string secondType, string marker)
    {
        var a = Of(firstType, marker == "different" ? "the database is unreachable" : "boom");
        var b = Of(secondType, marker == "different" ? "the file is locked" : "boom");

        Assert.NotEqual(a.Value, b.Value);
    }

    [Fact]
    public void KeepsTheNormalisedTextSoARecallCanBeChecked()
    {
        var signature = Of("System.Exception", "Order 4417 not found");

        Assert.Contains("<n>", signature.Normalised, StringComparison.Ordinal);
        Assert.Contains("System.Exception", signature.Normalised, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two unparseable blobs of generic output are not the same error just because
    /// neither carried a header.
    /// </summary>
    [Fact]
    public void OutputWithNoErrorFallsBackToItsKind()
    {
        var generic = SignatureCalculator.Compute(null, CaptureKind.Generic);
        var test = SignatureCalculator.Compute(null, CaptureKind.Test);

        Assert.NotEqual(generic.Value, test.Value);
    }

    [Fact]
    public void IsStableAcrossCalls()
    {
        var first = Of("System.Exception", "Order 4417 not found");
        var second = Of("System.Exception", "Order 4417 not found");

        Assert.Equal(first.Value, second.Value);
    }
}

/// <summary>The SQLite case store.</summary>
public sealed class CaseStoreTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-store-" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "cases.db");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    private static ErrorSignature Signature(string message = "Order 4417 not found") =>
        SignatureCalculator.Compute(
            new CapturedError { Type = "System.InvalidOperationException", Message = message },
            CaptureKind.Exception);

    private static CaseRecord NewCase(string projectRoot, ErrorSignature signature, DateTimeOffset at) => new()
    {
        ProjectRoot = projectRoot,
        Signature = signature,
        Kind = CaptureKind.Exception,
        ErrorType = "System.InvalidOperationException",
        ErrorMessage = "Order 4417 not found",
        RawInput = "System.InvalidOperationException: Order 4417 not found",
        At = at,
    };

    [Fact]
    public void RoundTripsACaseAndFindsItBySignature()
    {
        using var store = new CaseStore(DatabasePath);
        Assert.True(store.IsAvailable, store.Unavailable);

        var signature = Signature();
        Assert.NotNull(store.Record(NewCase(@"C:\Projects\App", signature, Now)));

        var prior = store.FindPrior(@"C:\Projects\App", signature);

        Assert.NotNull(prior);
        Assert.Equal(1, prior!.OccurrenceCount);
        Assert.Equal(CaseStatus.Analysed, prior.Status);
    }

    [Fact]
    public void CountsRepeatedOccurrences()
    {
        using var store = new CaseStore(DatabasePath);
        var signature = Signature();

        store.Record(NewCase(@"C:\Projects\App", signature, Now.AddDays(-2)));
        store.Record(NewCase(@"C:\Projects\App", signature, Now.AddDays(-1)));
        store.Record(NewCase(@"C:\Projects\App", signature, Now));

        var prior = store.FindPrior(@"C:\Projects\App", signature);

        Assert.Equal(3, prior!.OccurrenceCount);
        Assert.True(prior.FirstSeenAt < prior.LastSeenAt);
    }

    /// <summary>
    /// FR-019. A recall from somebody else's codebase would be worse than no recall.
    /// </summary>
    [Fact]
    public void ScopesLookupToTheProject()
    {
        using var store = new CaseStore(DatabasePath);
        var signature = Signature();

        store.Record(NewCase(@"C:\Projects\Alpha", signature, Now));

        Assert.NotNull(store.FindPrior(@"C:\Projects\Alpha", signature));
        Assert.Null(store.FindPrior(@"C:\Projects\Beta", signature));
    }

    /// <summary>
    /// A trailing separator or different casing is the same checkout, and treating it
    /// as a second project would lose the developer's history for no visible reason.
    /// </summary>
    [Fact]
    public void TreatsEquivalentProjectPathsAsOneProject()
    {
        using var store = new CaseStore(DatabasePath);
        var signature = Signature();

        store.Record(NewCase(@"C:\Projects\App", signature, Now));

        Assert.NotNull(store.FindPrior(@"C:\Projects\App\", signature));
    }

    [Fact]
    public void MarksCasesSolved()
    {
        using var store = new CaseStore(DatabasePath);
        var signature = Signature();
        store.Record(NewCase(@"C:\Projects\App", signature, Now));

        var updated = store.MarkSolved(@"C:\Projects\App", signature, Now);

        Assert.Equal(1, updated);
        Assert.Equal(CaseStatus.Solved, store.FindPrior(@"C:\Projects\App", signature)!.Status);
    }

    [Fact]
    public void ReturnsNothingForAnUnseenSignature()
    {
        using var store = new CaseStore(DatabasePath);

        Assert.Null(store.FindPrior(@"C:\Projects\App", Signature("never seen")));
    }

    /// <summary>
    /// FR-020. A developer runs this while something is already broken; a bad store is
    /// not a reason to withhold the analysis they came for.
    /// </summary>
    [Fact]
    public void DegradesRatherThanThrowingWhenTheStoreCannotBeOpened()
    {
        // A path whose parent is a file, not a directory.
        Directory.CreateDirectory(_directory);
        var blocker = Path.Combine(_directory, "blocker");
        File.WriteAllText(blocker, "not a directory");

        using var store = new CaseStore(Path.Combine(blocker, "cases.db"));

        Assert.False(store.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(store.Unavailable));

        // Every operation is a no-op rather than a throw.
        Assert.Null(store.FindPrior(@"C:\Projects\App", Signature()));
        Assert.Null(store.Record(NewCase(@"C:\Projects\App", Signature(), Now)));
        Assert.Equal(0, store.MarkSolved(@"C:\Projects\App", Signature(), Now));
    }

    /// <summary>
    /// The gotcha the AOT spike caught by failing to delete its own database.
    /// </summary>
    /// <remarks>
    /// Microsoft.Data.Sqlite pools connections by default, and a pooled handle holds
    /// the file open past Dispose. For a tool that runs for one command and exits,
    /// that means a lock left behind on a user's file.
    /// </remarks>
    [Fact]
    public void LeavesTheDatabaseFileUnlockedAfterDisposal()
    {
        using (var store = new CaseStore(DatabasePath))
        {
            store.Record(NewCase(@"C:\Projects\App", Signature(), Now));
        }

        // If a pooled connection still held the file, this would throw.
        var exception = Record.Exception(() => File.Delete(DatabasePath));

        Assert.Null(exception);
    }

    [Fact]
    public void SurvivesBeingOpenedTwice()
    {
        using var first = new CaseStore(DatabasePath);
        first.Record(NewCase(@"C:\Projects\App", Signature(), Now));

        using var second = new CaseStore(DatabasePath);

        Assert.True(second.IsAvailable, second.Unavailable);
        Assert.NotNull(second.FindPrior(@"C:\Projects\App", Signature()));
    }
}
