using System.Text.Json.Nodes;
using Backstory.Domain;

using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>The Week 2 store, reached through the interface.</summary>
/// <remarks>
/// One property carries the weight here: <b>a case belongs to a project, and a case
/// from another project is unreachable.</b> Scoped for the same reason
/// <c>FindPrior</c> is — the store spans every project a developer has used, and an
/// endpoint that would fetch any case by number turns one inspectable file into a way
/// of reading yesterday's error from a client's repository while pointed at an open
/// source one.
/// <para>
/// It answers 404 rather than 403, and that is not politeness. "You may not see that"
/// tells the caller it is there; "no such case" tells them nothing at all.
/// </para>
/// </remarks>
public sealed class CasesHandlerTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-cases-" + Guid.NewGuid().ToString("N"));

    private readonly string _mine;
    private readonly string _theirs;

    public CasesHandlerTests()
    {
        _mine = Path.Combine(_directory, "mine");
        _theirs = Path.Combine(_directory, "theirs");

        foreach (var root in new[] { _mine, _theirs })
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            File.WriteAllText(
                Path.Combine(root, "src", "OrderService.cs"),
                "class OrderService\n{\n    string Find(int id) => null!;\n}\n");
        }
    }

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

    private string StorePath => Path.Combine(_directory, "cases.db");

    private UiState State(string? root) => new(StorePath, root);

    /// <summary>Files one case against a project and returns its id.</summary>
    private long Record(string projectRoot, string message)
    {
        using var store = new CaseStore(StorePath);
        Assert.True(store.IsAvailable, store.Unavailable);

        var signature = SignatureCalculator.Compute(
            new CapturedError { Type = "System.InvalidOperationException", Message = message },
            CaptureKind.Exception);

        var id = store.Record(new CaseRecord
        {
            ProjectRoot = projectRoot,
            Signature = signature,
            Kind = CaptureKind.Exception,
            ErrorType = "System.InvalidOperationException",
            ErrorMessage = message,
            RawInput = $"System.InvalidOperationException: {message}\n"
                     + "   at Sample.Orders.OrderService.Find(Int32 id) in /build/src/OrderService.cs:line 3\n",
            At = Now,
        });

        Assert.NotNull(id);
        return id!.Value;
    }

    private static JsonNode Parse(HandlerResponse response) => JsonNode.Parse(response.Text)!;

    /// <summary>FR-023: error type, when, and whether it was solved.</summary>
    [Fact]
    public void ItListsTheCasesFiledAgainstThisProject()
    {
        // Two different errors, not the same error twice: the signature normalises
        // identifiers away on purpose, so "Order 4417" and "Order 9002" are one error
        // seen twice and would collapse into a single row.
        Record(_mine, "Order 4417 not found");
        Record(_mine, "the connection pool was exhausted");

        var cases = Parse(State(_mine).Cases.List(null))["cases"]!.AsArray();

        Assert.Equal(2, cases.Count);

        foreach (var one in cases)
        {
            Assert.Equal("System.InvalidOperationException", one!["error_type"]!.GetValue<string>());
            Assert.NotNull(one["created_at"]);
            Assert.NotNull(one["status"]);
            Assert.NotNull(one["occurrence_count"]);
        }
    }

    /// <summary>A case from another project is not in the list.</summary>
    [Fact]
    public void ACaseFromAnotherProjectIsNotListed()
    {
        Record(_theirs, "Order 4417 not found");

        Assert.Empty(Parse(State(_mine).Cases.List(null))["cases"]!.AsArray());
    }

    /// <summary>FR-025: no list at all, rather than an empty-state card.</summary>
    /// <remarks>
    /// The front end renders nothing when the array is empty, and this asserts the
    /// endpoint gives it that chance — an "empty" answer with a placeholder row in it
    /// would put a dashboard on a screen Section 7.2 is emphatic about keeping bare.
    /// </remarks>
    [Fact]
    public void WithNoCasesTheListIsEmptyRatherThanFurnished()
    {
        var cases = Parse(State(_mine).Cases.List(null))["cases"]!.AsArray();

        Assert.Empty(cases);
    }

    /// <summary>Before a project is chosen there is nothing to list, and that is not an error.</summary>
    [Fact]
    public void WithNoProjectTheListIsEmptyAndSucceeds()
    {
        var response = State(null).Cases.List(null);

        Assert.Equal(200, response.Status);
        Assert.Empty(Parse(response)["cases"]!.AsArray());
    }

    /// <summary>A caller cannot ask for more than the cap, or for a negative number.</summary>
    [Theory]
    [InlineData("1", 1)]
    [InlineData("0", 1)]
    [InlineData("-5", 3)]
    [InlineData("9999", 3)]
    [InlineData("not-a-number", 3)]
    [InlineData(null, 3)]
    public void TheLimitIsClampedRatherThanTrusted(string? requested, int expected)
    {
        Record(_mine, "the connection pool was exhausted");
        Record(_mine, "no route to the payment gateway");
        Record(_mine, "the certificate has expired");

        var cases = Parse(State(_mine).Cases.List(requested))["cases"]!.AsArray();

        Assert.Equal(expected, cases.Count);
    }

    /// <summary>Reopening a case re-analyses its text against the project as it is now.</summary>
    /// <remarks>
    /// Re-analysed rather than replayed: the code has moved on since the case was filed,
    /// which is usually the whole reason a developer is looking at it again.
    /// </remarks>
    [Fact]
    public void ReopeningACaseReturnsAFreshAnalysisOfTheStoredText()
    {
        var id = Record(_mine, "Order 4417 not found");

        var response = State(_mine).Cases.One($"/api/cases/{id}");

        Assert.Equal(200, response.Status);

        var document = Parse(response);
        Assert.Equal(2, document["schema_version"]!.GetValue<int>());
        Assert.Contains("Order 4417", document["raw_input"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>A case from another project is a 404, not a 403.</b>
    /// </summary>
    /// <remarks>
    /// The case exists, and the answer is indistinguishable from one where it does not.
    /// A 403 would confirm that case 1 belongs to <i>some</i> project, which is the one
    /// thing scoping exists to withhold.
    /// </remarks>
    [Fact]
    public void ACaseFromAnotherProjectIsUnreachable()
    {
        var theirs = Record(_theirs, "Order 4417 not found");

        var refused = State(_mine).Cases.One($"/api/cases/{theirs}");
        var absent = State(_mine).Cases.One("/api/cases/999999");

        Assert.Equal(404, refused.Status);
        Assert.Equal(404, absent.Status);
        Assert.Equal(refused.Text, absent.Text);
    }

    [Fact]
    public void AnAbsentCaseIsA404() =>
        Assert.Equal(404, State(_mine).Cases.One("/api/cases/12345").Status);

    /// <summary>An id that is not a number is the same answer as one that is not there.</summary>
    [Theory]
    [InlineData("/api/cases/../projects")]
    [InlineData("/api/cases/1;drop")]
    [InlineData("/api/cases/-1")]
    [InlineData("/api/cases/")]
    [InlineData("/api/cases/9999999999999999999999")]
    public void AnIdThatIsNotANumberIsAlsoA404(string path)
    {
        var response = State(_mine).Cases.One(path);

        Assert.Equal(404, response.Status);
        Assert.Contains("no such case", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ReopeningBeforeAProjectIsChosenSaysSo()
    {
        var response = State(null).Cases.One("/api/cases/1");

        Assert.Equal(400, response.Status);
        Assert.Contains("choose a project", response.Text, StringComparison.Ordinal);
    }

    /// <summary>The same paste twice is one case with a count, not two rows.</summary>
    [Fact]
    public void TheSameErrorSeenTwiceIsOneCase()
    {
        Record(_mine, "Order 4417 not found");
        Record(_mine, "Order 4417 not found");

        var cases = Parse(State(_mine).Cases.List(null))["cases"]!.AsArray();

        var one = Assert.Single(cases);
        Assert.Equal(2, one!["occurrence_count"]!.GetValue<int>());
    }
}
