using System.Net;

namespace Backstory.Ui;

/// <summary>Why a request was refused, or that it was not.</summary>
public enum GuardOutcome
{
    Allowed,
    WrongMethod,
    Refused,
}

/// <summary>Decides who may talk to the interface.</summary>
/// <remarks>
/// Four checks, defending against different attackers, which is why there are four and
/// not one.
/// <list type="number">
/// <item><b>Host.</b> The socket is already bound to loopback, so this is belt and
/// braces — but it also catches a DNS-rebinding attempt, where a hostname the attacker
/// controls resolves to 127.0.0.1 and the browser treats their origin as ours.</item>
/// <item><b>Origin.</b> A page at any other origin issuing a cross-site request carries
/// its own origin here. This is the check that stops a website driving the
/// interface.</item>
/// <item><b>Sec-Fetch-Site.</b> Sent by the browser, not the page, and therefore not
/// forgeable by script. Belongs beside Origin rather than instead of it: a non-browser
/// caller simply omits both.</item>
/// <item><b>Session token.</b> What a non-browser process on the machine cannot know.
/// The other three are about browsers; this one is about everything else.</item>
/// </list>
/// <para>
/// A refusal says only that it was refused. Telling a caller <i>which</i> check it
/// failed would let it probe: a page learning that its origin was wrong but its token
/// right has learned something worth knowing.
/// </para>
/// </remarks>
public static class RequestGuard
{
    /// <summary>The header the interface sends its token in.</summary>
    public const string TokenHeader = "X-Backstory-Session";

    /// <summary>
    /// Checks one request.
    /// </summary>
    /// <param name="requiresToken">
    /// False for the shell and its assets only. The browser cannot present a token it
    /// has not been given yet, and the first request is how it gets one. Every other
    /// check still applies to them.
    /// </param>
    public static GuardOutcome Check(
        HttpListenerRequest request,
        SessionToken token,
        string expectedOrigin,
        string expectedHost,
        string method,
        bool requiresToken)
    {
        if (!string.Equals(request.HttpMethod, method, StringComparison.Ordinal))
        {
            return GuardOutcome.WrongMethod;
        }

        var host = request.Headers["Host"];
        if (host is null || !string.Equals(host, expectedHost, StringComparison.OrdinalIgnoreCase))
        {
            return GuardOutcome.Refused;
        }

        // Absent is allowed: a same-origin GET does not carry an Origin header, and
        // neither does a request from a terminal. Present and wrong is not.
        var origin = request.Headers["Origin"];
        if (origin is not null && !string.Equals(origin, expectedOrigin, StringComparison.Ordinal))
        {
            return GuardOutcome.Refused;
        }

        // "none" is a user typing the address; "same-origin" is our own page. Anything
        // else is another site, and the browser is telling us so.
        var site = request.Headers["Sec-Fetch-Site"];
        if (site is not null
            && !string.Equals(site, "same-origin", StringComparison.Ordinal)
            && !string.Equals(site, "none", StringComparison.Ordinal))
        {
            return GuardOutcome.Refused;
        }

        if (requiresToken && !token.Matches(request.Headers[TokenHeader]))
        {
            return GuardOutcome.Refused;
        }

        return GuardOutcome.Allowed;
    }
}
