using System.Net;
using System.Text;

namespace Backstory.Ui;

/// <summary>Writes every response, and the headers that go on all of them.</summary>
/// <remarks>
/// One place, so the security headers cannot be forgotten on the one endpoint somebody
/// adds in a hurry. The Content-Security-Policy is the third line of defence behind
/// the request guard and <c>textContent</c>: it means a page that somehow executed
/// injected script still could not reach anywhere to send what it read.
/// <para>
/// <c>connect-src 'self'</c> in particular is what makes FR-031 hold inside the browser
/// as well as outside it — the interface cannot fetch another origin even if something
/// asked it to.
/// </para>
/// </remarks>
public static class ResponseWriter
{
    private const string ContentSecurityPolicy =
        "default-src 'none'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        "img-src 'self' data:; " +
        "connect-src 'self'; " +
        "font-src 'self'; " +
        "form-action 'none'; " +
        "frame-ancestors 'none'; " +
        "base-uri 'none'";

    /// <summary>The headers every response carries, whether or not it has a body.</summary>
    /// <remarks>
    /// Named and applied in one place so that a 204, an error and an asset cannot drift
    /// apart. A security header present on seven responses out of eight is not a
    /// security header.
    /// </remarks>
    public static readonly IReadOnlyDictionary<string, string> SecurityHeaders =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Content-Security-Policy"] = ContentSecurityPolicy,
            ["X-Content-Type-Options"] = "nosniff",
            ["Referrer-Policy"] = "no-referrer",

            // The interface holds a developer's source. Nothing about it should outlive
            // the response in a proxy, a history entry, or a referrer sent anywhere.
            ["Cache-Control"] = "no-store",
        };

    /// <summary>Puts a handler's answer on the wire.</summary>
    public static void Send(HttpListenerResponse response, in HandlerResponse answer)
    {
        if (answer.ContentType.Length == 0)
        {
            Empty(response, answer.Status);
            return;
        }

        Write(response, answer.Status, answer.ContentType, answer.Body);
    }

    public static void Write(HttpListenerResponse response, int status, string contentType, ReadOnlySpan<byte> body)
    {
        response.StatusCode = status;
        response.ContentType = contentType;

        Harden(response);
        response.ContentLength64 = body.Length;

        try
        {
            response.OutputStream.Write(body);
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            // The browser went away mid-response. Nothing to do and nothing to report:
            // a closed tab is not an error.
        }
        finally
        {
            Close(response);
        }
    }

    public static void Empty(HttpListenerResponse response, int status)
    {
        response.StatusCode = status;
        Harden(response);
        response.ContentLength64 = 0;
        Close(response);
    }

    private static void Harden(HttpListenerResponse response)
    {
        foreach (var (name, value) in SecurityHeaders)
        {
            response.Headers[name] = value;
        }
    }

    private static void Close(HttpListenerResponse response)
    {
        try
        {
            response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
        {
        }
    }
}
