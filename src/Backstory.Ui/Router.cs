using System.Net;
using System.Text;

namespace Backstory.Ui;

/// <summary>Path and method to handler, and the only place HTTP is spoken.</summary>
/// <remarks>
/// A <c>switch</c>, not a framework. There are eight endpoints and Principle IX forbids
/// growing into the surface a router would pay for; an attribute-scanning registry
/// would also be reflection, which Native AOT does not allow.
/// <para>
/// The guard runs here rather than inside each handler. A check every handler must
/// remember is a check one handler will eventually forget, and the one that forgets
/// will be the one added in a hurry.
/// </para>
/// <para>
/// Reading the body and the query string also happens here, so the handlers take plain
/// values and return a <see cref="HandlerResponse"/>. That is the same rule the inner
/// layers follow — return a value, let delivery decide what it means — and it is what
/// lets the handlers be tested at all, since the test project may not open a listener.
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
            Guard(context, method, requiresToken: true,
                _ => HandlerResponse.Error(404, "no such endpoint."));

            return;
        }

        Guard(context, expected, requiresToken: true, handler);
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
    private (string Method, Func<HttpListenerRequest, HandlerResponse>? Handler) Route(string path, string method) => path switch
    {
        "/api/heartbeat" => ("POST", Heartbeat),
        "/api/projects" when method == "POST" => ("POST", r => _state.Projects.Choose(RequestBody.Read(r))),
        "/api/projects" => ("GET", _ => _state.Projects.List()),
        "/api/browse" => ("GET", r => _state.Browse.List(r.QueryString["path"])),
        "/api/analyze" => ("POST", r => _state.Analyze.Run(RequestBody.Read(r))),
        "/api/cases" => ("GET", r => _state.Cases.List(r.QueryString["limit"])),
        "/api/brief" => ("POST", r => _state.Brief.Compose(RequestBody.Read(r))),
        "/api/agent" when method == "POST" => ("POST", r => _state.Agent.Save(RequestBody.Read(r))),
        "/api/agent" when method == "DELETE" => ("DELETE", _ => _state.Agent.Remove()),
        "/api/agent" => ("GET", _ => _state.Agent.Read()),
        "/api/run" => ("POST", r => _state.Run.Start(RequestBody.Read(r))),
        _ when path.EndsWith("/stop", StringComparison.Ordinal)
            && path.StartsWith("/api/run/", StringComparison.Ordinal) => ("POST", _ => _state.Run.Stop(path)),
        _ when path.EndsWith("/solution", StringComparison.Ordinal)
            && path.StartsWith("/api/run/", StringComparison.Ordinal) => ("GET", _ => _state.Run.Solution(path)),
        _ when path.EndsWith("/sent", StringComparison.Ordinal)
            && path.StartsWith("/api/run/", StringComparison.Ordinal) => ("GET", _ => _state.Run.Sent(path)),
        _ when path.EndsWith("/follow-up", StringComparison.Ordinal)
            && path.StartsWith("/api/run/", StringComparison.Ordinal) => ("POST", r => _state.Run.FollowUp(path, RequestBody.Read(r))),
        _ when path.EndsWith("/solved", StringComparison.Ordinal)
            && path.StartsWith("/api/cases/", StringComparison.Ordinal) => ("POST", _ => _state.Solve.Solve(path)),
        _ when path.StartsWith("/api/run/", StringComparison.Ordinal) => ("GET", r => _state.Run.Poll(path, r.QueryString["from"])),
        _ when path.StartsWith("/api/cases/", StringComparison.Ordinal) => ("GET", _ => _state.Cases.One(path)),
        _ => (string.Empty, null),
    };

    private void ServeAsset(HttpListenerContext context, string path)
    {
        Guard(context, "GET", requiresToken: false, _ =>
        {
            var body = StaticAssets.Read(path);

            if (body is null)
            {
                return HandlerResponse.Error(404, "no such asset.");
            }

            // The shell carries the session token to the browser. It is the one place
            // the token appears, and the same-origin policy is what keeps it there.
            if (path == "/")
            {
                var html = Encoding.UTF8.GetString(body).Replace(
                    "{{session}}", _host.Token.Value, StringComparison.Ordinal);

                body = Encoding.UTF8.GetBytes(html);
            }

            return new HandlerResponse
            {
                Status = 200,
                ContentType = StaticAssets.ContentType(path),
                Body = body,
            };
        });
    }

    private HandlerResponse Heartbeat(HttpListenerRequest request)
    {
        _host.Lifetime.Beat();
        return HandlerResponse.Empty(204);
    }

    private void Guard(
        HttpListenerContext context,
        string method,
        bool requiresToken,
        Func<HttpListenerRequest, HandlerResponse> allowed)
    {
        var outcome = RequestGuard.Check(
            RequestFacts.From(context.Request),
            _host.Token,
            _host.Origin,
            $"127.0.0.1:{_host.Port}",
            method,
            requiresToken);

        if (outcome == GuardOutcome.Allowed)
        {
            // Every admitted request counts as attention, which is what HostLifetime's
            // own docstring says and what Week 4 relies on: a developer watching a run
            // polls several times a second, and a host that only counted the dedicated
            // heartbeat would be measuring the wrong thing. A refused request does not
            // count — otherwise anything on the machine could keep the host alive.
            _host.Lifetime.Beat();
        }

        var response = outcome switch
        {
            GuardOutcome.Allowed => allowed(context.Request),
            GuardOutcome.WrongMethod => HandlerResponse.Error(405, "that endpoint does not accept this method."),
            _ => HandlerResponse.Error(403, "refused."),
        };

        ResponseWriter.Send(context.Response, response);
    }
}
