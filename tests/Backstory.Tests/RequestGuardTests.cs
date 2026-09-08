using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>Who is allowed to talk to the interface, and who is not.</summary>
/// <remarks>
/// <b>This is the test that stops a page open in the developer's browser driving a
/// program that reads their source.</b> Loopback is not a boundary: any page on any
/// site can issue a request to <c>127.0.0.1:7717</c>, and this particular port answers
/// with file contents, Git history and an uncommitted diff.
/// <para>
/// Four checks, four attackers. A website driving the interface is stopped by
/// <c>Origin</c> and by <c>Sec-Fetch-Site</c>; a hostname the attacker controls
/// resolving to loopback is stopped by <c>Host</c>; another process on the machine is
/// stopped by the token, which is the only one of the four that is not about browsers.
/// Each is asserted separately, because a guard that passes as a whole while one check
/// has quietly stopped working is a guard with three defences.
/// </para>
/// </remarks>
public sealed class RequestGuardTests
{
    private const string Host = "127.0.0.1:7717";
    private const string Origin = "http://127.0.0.1:7717";

    private readonly SessionToken _token = new();

    /// <summary>The interface's own request: same origin, right host, right token.</summary>
    private RequestFacts Ours(string method = "GET") => new()
    {
        Method = method,
        Host = Host,
        Origin = Origin,
        SecFetchSite = "same-origin",
        Token = _token.Value,
    };

    private GuardOutcome Check(RequestFacts facts, string method = "GET", bool requiresToken = true) =>
        RequestGuard.Check(facts, _token, Origin, Host, method, requiresToken);

    [Fact]
    public void TheInterfacesOwnRequestIsAllowed() =>
        Assert.Equal(GuardOutcome.Allowed, Check(Ours()));

    /// <summary>A developer typing the address, before any script has run.</summary>
    /// <remarks>
    /// A top-level navigation carries no <c>Origin</c> and <c>Sec-Fetch-Site: none</c>.
    /// If this were refused the interface could never load, so it is asserted rather
    /// than assumed — the temptation when hardening is to require both headers, and
    /// this records why that would be wrong.
    /// </remarks>
    [Fact]
    public void ATypedAddressIsAllowedToFetchTheShell()
    {
        var typed = new RequestFacts { Method = "GET", Host = Host, SecFetchSite = "none" };

        Assert.Equal(GuardOutcome.Allowed, Check(typed, requiresToken: false));
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://localhost:7717")]
    [InlineData("http://127.0.0.1:7718")]
    [InlineData("null")]
    public void AForeignOriginIsRefused(string origin) =>
        Assert.Equal(GuardOutcome.Refused, Check(Ours() with { Origin = origin }));

    /// <summary>
    /// <c>Sec-Fetch-Site</c> is set by the browser, not by the page, so a site cannot
    /// forge it.
    /// </summary>
    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public void ACrossSiteFetchIsRefused(string site) =>
        Assert.Equal(GuardOutcome.Refused, Check(Ours() with { SecFetchSite = site }));

    /// <summary>
    /// DNS rebinding: a name the attacker controls resolves to loopback, so the browser
    /// treats their origin as ours and sends their host header.
    /// </summary>
    [Theory]
    [InlineData("evil.example.com")]
    [InlineData("localhost:7717")]
    [InlineData("127.0.0.1:7718")]
    [InlineData(null)]
    public void AForeignHostIsRefused(string? host) =>
        Assert.Equal(GuardOutcome.Refused, Check(Ours() with { Host = host }));

    [Fact]
    public void AWrongTokenIsRefused() =>
        Assert.Equal(GuardOutcome.Refused, Check(Ours() with { Token = new SessionToken().Value }));

    [Fact]
    public void AMissingTokenIsRefused() =>
        Assert.Equal(GuardOutcome.Refused, Check(Ours() with { Token = null }));

    /// <summary>A token of the right length but the wrong value is still refused.</summary>
    /// <remarks>
    /// The comparison is constant-time and works on bytes; this is the case that would
    /// pass if a length check were ever mistaken for the comparison itself.
    /// </remarks>
    [Fact]
    public void ATokenOfTheRightShapeButTheWrongValueIsRefused()
    {
        var near = _token.Value[..^1] + (_token.Value[^1] == 'A' ? 'B' : 'A');

        Assert.Equal(near.Length, _token.Value.Length);
        Assert.Equal(GuardOutcome.Refused, Check(Ours() with { Token = near }));
    }

    /// <summary>
    /// The exemption is for the shell and its assets only, and it exempts the token
    /// alone.
    /// </summary>
    /// <remarks>
    /// The browser cannot present a token it has not been given, and the first request
    /// is how it gets one. That concession must not carry the other three checks with
    /// it, or the exemption becomes the way in.
    /// </remarks>
    [Fact]
    public void TheAssetExemptionStillChecksOriginHostAndSite()
    {
        var attacker = new RequestFacts
        {
            Method = "GET",
            Host = Host,
            Origin = "https://example.com",
            SecFetchSite = "cross-site",
        };

        Assert.Equal(GuardOutcome.Refused, Check(attacker, requiresToken: false));
    }

    [Fact]
    public void TheWrongMethodIsDistinguishedFromARefusal() =>
        Assert.Equal(GuardOutcome.WrongMethod, Check(Ours("POST"), method: "GET"));

    /// <summary>
    /// The method is checked before anything else, so a wrong method never reports on
    /// the token.
    /// </summary>
    /// <remarks>
    /// Order matters here: the method outcome is the one refusal that is distinguishable
    /// from the rest, and a caller that could reach it without a token would have found
    /// an oracle for probing which endpoints exist.
    /// </remarks>
    [Fact]
    public void AWrongMethodWithNoTokenIsStillOnlyAWrongMethod() =>
        Assert.Equal(GuardOutcome.WrongMethod, Check(Ours("DELETE") with { Token = null }, method: "GET"));

    /// <summary>Every refusal is the same refusal.</summary>
    /// <remarks>
    /// A caller learning that its origin was wrong but its token right has learned
    /// something worth knowing. The enum has one refusal value for that reason, and
    /// this asserts nobody has added a second.
    /// </remarks>
    [Fact]
    public void ARefusalDoesNotSayWhichCheckFailed()
    {
        var refusals = Enum.GetValues<GuardOutcome>()
            .Where(o => o is not (GuardOutcome.Allowed or GuardOutcome.WrongMethod))
            .ToList();

        Assert.Single(refusals);
    }

    /// <summary>The header name the interface and the guard agree on.</summary>
    [Fact]
    public void TheTokenTravelsInTheHeaderTheFrontEndSends()
    {
        var appJs = System.Text.Encoding.UTF8.GetString(StaticAssets.Read("/app.js")!);

        Assert.Contains(RequestGuard.TokenHeader, appJs, StringComparison.Ordinal);
    }
}
