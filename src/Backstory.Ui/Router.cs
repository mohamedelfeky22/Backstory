using System.Net;
using System.Text;

namespace Backstory.Ui;

/// <summary>Path and method to handler.</summary>
/// <remarks>
/// A <c>switch</c>, not a framework. There are eight endpoints and Principle IX forbids
/// growing into the surface a router would pay for; an attribute-scanning registry
/// would also be reflection, which Native AOT does not allow.
/// <para>
/// The guard runs here rather than inside each handler. A check every handler must
/// remember is a check one handler will eventually forget, and the one that forgets
/// will be the one added in a hurry.
/// </para>
/// </remarks>
public sealed class Router(LocalHost host, UiState state)
{
    private readonly LocalHost _host = host;
    private readonly UiState _state = state;

    public void Handle(HttpListenerContext context)
    {
        var path = context.Request.Url?.AbsolutePath ?? "/";
        var method = context.Request.HttpMethod;

        // Assets are exempt from the token check and from nothing else: the browser
        // cannot present a token it has not been given, and this is how it gets one.
        if (StaticAssets.Has(path))
        {
            ServeAsset(context, path);
            return;
        }

        var (expected, handler) = Route(path, method);

        if (handler is null)
        {
            // Guarded before answering, and refused rather than "not found": telling an
            // unauthorised caller which paths exist is telling it something.
            Guard(context, method, requiresToken: true, () =>
                ResponseWriter.Error(context.Response, 404, "no such endpoint."));

            return;
        }

        Guard(context, expected, requiresToken: true, () => handler(context));
    }

    /// <summary>
    /// The handler for a path, and the method it expects.
    /// </summary>
    /// <remarks>
    /// The method is a parameter rather than state because requests are dispatched to
    /// the thread pool: a field holding "the method being routed" would be read by one
    /// request while another wrote it, and the resulting bug would appear only under
    /// two simultaneous pastes.
    /// </remarks>
    private (string Method, Action<HttpListenerContext>? Handler) Route(string path, string method) => path switch
    {
        "/api/heartbeat" => ("POST", Heartbeat),
        "/api/projects" when method == "POST" => ("POST", _state.Projects.Choose),
        "/api/projects" => ("GET", _state.Projects.List),
        "/api/browse" => ("GET", _state.Browse.List),
        "/api/analyze" => ("POST", _state.Analyze.Run),
        "/api/cases" => ("GET", _state.Cases.List),
        "/api/brief" => ("POST", _state.Brief.Compose),
        _ when path.StartsWith("/api/cases/", StringComparison.Ordinal) => ("GET", _state.Cases.One),
        _ => (string.Empty, null),
    };

    private void ServeAsset(HttpListenerContext context, string path)
    {
        Guard(context, "GET", requiresToken: false, () =>
        {
            var body = StaticAssets.Read(path);

            if (body is null)
            {
                ResponseWriter.Error(context.Response, 404, "no such asset.");
                return;
            }

            // The shell carries the session token to the browser. It is the one place
            // the token appears, and the same-origin policy is what keeps it there.
            if (path == "/")
            {
                var html = Encoding.UTF8.GetString(body).Replace(
                    "{{session}}", _host.Token.Value, StringComparison.Ordinal);

                ResponseWriter.Write(context.Response, 200, StaticAssets.ContentType(path), Encoding.UTF8.GetBytes(html));
                return;
            }

            ResponseWriter.Write(context.Response, 200, StaticAssets.ContentType(path), body);
        });
    }

    private void Heartbeat(HttpListenerContext context)
    {
        _host.Lifetime.Beat();
        ResponseWriter.Empty(context.Response, 204);
    }

    private void Guard(HttpListenerContext context, string method, bool requiresToken, Action allowed)
    {
        var outcome = RequestGuard.Check(
            context.Request,
            _host.Token,
            _host.Origin,
            $"127.0.0.1:{_host.Port}",
            method,
            requiresToken);

        switch (outcome)
        {
            case GuardOutcome.Allowed:
                allowed();
                break;

            case GuardOutcome.WrongMethod:
                ResponseWriter.Error(context.Response, 405, "that endpoint does not accept this method.");
                break;

            default:
                ResponseWriter.Error(context.Response, 403, "refused.");
                break;
        }
    }
}
