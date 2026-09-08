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

    public static void Write(HttpListenerResponse response, int status, string contentType, ReadOnlySpan<byte> body)
    {
        response.StatusCode = status;
        response.ContentType = contentType;

        response.Headers["Content-Security-Policy"] = ContentSecurityPolicy;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Cache-Control"] = "no-store";

        // The interface holds a developer's source. Nothing about it should outlive
        // the response in a proxy, a history entry, or a referrer sent anywhere.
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

    public static void Json(HttpListenerResponse response, int status, ReadOnlySpan<byte> utf8Json) =>
        Write(response, status, "application/json; charset=utf-8", utf8Json);

    public static void Json(HttpListenerResponse response, int status, string json) =>
        Json(response, status, Encoding.UTF8.GetBytes(json));

    public static void Empty(HttpListenerResponse response, int status)
    {
        response.StatusCode = status;
        response.Headers["Content-Security-Policy"] = ContentSecurityPolicy;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = 0;
        Close(response);
    }

    /// <summary>
    /// A failure a developer can act on.
    /// </summary>
    /// <remarks>
    /// A sentence, never a stack trace and never a raw exception message. The product
    /// exists to read stack traces; producing one of its own on a screen would be both
    /// unhelpful and a way to leak a path the caller had no business knowing.
    /// </remarks>
    public static void Error(HttpListenerResponse response, int status, string sentence) =>
        Json(response, status, JsonText.Object("error", sentence));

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
