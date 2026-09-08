using System.Net;

namespace Backstory.Ui;

/// <summary>The five things about a request that decide whether it is answered.</summary>
/// <remarks>
/// <see cref="RequestGuard"/> reads these rather than an <c>HttpListenerRequest</c>, and
/// the reason is that the guard is the security surface of the week: who may talk to a
/// port that reads a developer's source. A check that can only be exercised by binding
/// a real socket is a check that gets exercised rarely, and the test project is banned
/// from listening at all — so a guard shaped around the listener type would have been a
/// guard with no test behind it.
/// <para>
/// Reading the headers here and deciding there also puts every name the guard depends
/// on in one place. <c>Sec-Fetch-Site</c> spelled wrong in a header lookup fails open;
/// spelled wrong here it fails once, visibly, in the tests that name it.
/// </para>
/// </remarks>
public readonly record struct RequestFacts
{
    /// <summary>The method as the caller sent it.</summary>
    public required string Method { get; init; }

    /// <summary>The <c>Host</c> header. Absent is refused — a browser always sends one.</summary>
    public string? Host { get; init; }

    /// <summary>The <c>Origin</c> header, absent on a same-origin GET and on a terminal.</summary>
    public string? Origin { get; init; }

    /// <summary>The <c>Sec-Fetch-Site</c> header, set by the browser and not by the page.</summary>
    public string? SecFetchSite { get; init; }

    /// <summary>The session token the caller presented, if any.</summary>
    public string? Token { get; init; }

    /// <summary>Reads the facts off a real request.</summary>
    internal static RequestFacts From(HttpListenerRequest request) => new()
    {
        Method = request.HttpMethod,
        Host = request.Headers["Host"],
        Origin = request.Headers["Origin"],
        SecFetchSite = request.Headers["Sec-Fetch-Site"],
        Token = request.Headers[RequestGuard.TokenHeader],
    };
}
