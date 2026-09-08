using System.Net;

namespace Backstory.Ui;

/// <summary>Why the host could not start.</summary>
public sealed class LocalHostException(string message) : Exception(message);

/// <summary>The local interface: one listener, bound to loopback, for one developer.</summary>
/// <remarks>
/// <c>HttpListener</c> rather than a web framework, and the difference was measured
/// rather than argued — research R1 published both Native AOT and found Kestrel cost
/// 7.3 MB on a 5.3 MB binary to buy routing and dependency injection for eight local
/// endpoints with one user. Both cleared every budget; size was the only thing left to
/// decide it.
/// <para>
/// Bound to <c>127.0.0.1</c> and never <c>0.0.0.0</c>. Nothing off the machine can
/// reach it, which is the first of the four defences in <see cref="RequestGuard"/> and
/// the reason AC-14 stays as testable as it was: a packet capture sees nothing leave
/// and nothing arrive from outside.
/// </para>
/// </remarks>
public sealed class LocalHost : IDisposable
{
    /// <summary>
    /// The ports tried, in order.
    /// </summary>
    /// <remarks>
    /// Kestrel accepts port 0 and reports what it was given; <c>HttpListener</c> needs
    /// a concrete prefix, so a small range is tried instead. Ten is enough for a
    /// developer running two copies and a stale one, and few enough that failing says
    /// something real rather than hiding a problem behind a thousand attempts.
    /// </remarks>
    private const int FirstPort = 7717;
    private const int PortsToTry = 10;

    /// <summary>ERROR_ALREADY_EXISTS: the prefix conflicts with an existing registration.</summary>
    private const int PortInUse = 183;

    /// <summary>ERROR_ACCESS_DENIED: http.sys will not grant this prefix to this user.</summary>
    private const int AccessDenied = 5;

    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _stopping = new();

    public int Port { get; }

    public SessionToken Token { get; } = new();

    public HostLifetime Lifetime { get; }

    /// <summary>The one origin the interface will accept requests from.</summary>
    public string Origin { get; }

    /// <summary>
    /// Every address this host is listening on. One, and it is loopback.
    /// </summary>
    /// <remarks>
    /// Exposed so a test can say so. The difference between <c>127.0.0.1</c> and
    /// <c>0.0.0.0</c> is one character and the whole of AC-14: the second would put a
    /// program that reads a developer's source on every interface of their machine,
    /// and a code review is exactly the wrong instrument for catching it.
    /// </remarks>
    public IReadOnlyList<string> Prefixes { get; } = [];

    /// <summary>The address to give the developer.</summary>
    public string Url => Origin + "/";

    public LocalHost(HostLifetime? lifetime = null)
    {
        Lifetime = lifetime ?? new HostLifetime();

        string? lastRefusal = null;

        for (var offset = 0; offset < PortsToTry; offset++)
        {
            var port = FirstPort + offset;
            var prefix = $"http://127.0.0.1:{port}/";

            // A fresh listener per attempt, and not an economy to reverse: a failed
            // Start disposes the listener from the inside, so reusing the instance
            // throws ObjectDisposedException on the next Prefixes call rather than
            // moving on to the next port. Written the other way the fallback compiles,
            // reads correctly, and has never once worked — which is what the test that
            // holds every port found.
            var listener = new HttpListener();

            try
            {
                listener.Prefixes.Add(prefix);
                listener.Start();
            }
            catch (HttpListenerException taken) when (taken.ErrorCode == PortInUse)
            {
                // Genuinely occupied. Try the next.
                listener.Close();
                continue;
            }
            catch (HttpListenerException refused) when (refused.ErrorCode == AccessDenied)
            {
                // Not a busy port, and trying nine more would report the wrong cause.
                //
                // http.sys grants a standard user the right to listen on a specific
                // address literal; a wildcard prefix needs an administrator or a urlacl
                // reservation. Backstory binds 127.0.0.1 precisely so this cannot happen
                // — the loopback binding of Principle III is also what keeps the product
                // out of the elevation business — so arriving here means the prefix has
                // been changed, or something on the machine is denying it.
                listener.Close();

                throw new LocalHostException(
                    $"Windows refused to let Backstory listen on {prefix}. That is not a busy "
                    + "port: it means this address needs a reservation or administrator rights. "
                    + "Backstory does not need either on a normal machine, so something has "
                    + "changed the address it binds.");
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                // Anything else the operating system says about this port. Try the next,
                // and let the exhausted message below carry the last reason.
                lastRefusal = ex.Message;
                listener.Close();
                continue;
            }

            _listener = listener;
            Port = port;
            Origin = $"http://127.0.0.1:{port}";
            Prefixes = [prefix];
            return;
        }

        throw new LocalHostException(
            $"no free port between {FirstPort} and {FirstPort + PortsToTry - 1}. "
            + "Another copy of Backstory may already be running."
            + (lastRefusal is null ? string.Empty : $" The last attempt said: {lastRefusal}"));
    }

    /// <summary>
    /// Serves until the developer stops looking, or until cancelled.
    /// </summary>
    /// <remarks>
    /// Each request is handled on the thread pool rather than in this loop. An analysis
    /// takes up to two seconds, and a heartbeat arriving during one must not have to
    /// queue behind it — the host would time itself out while working.
    /// </remarks>
    public async Task RunAsync(Router router, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
        using var watchdog = StartWatchdog(linked);

        while (!linked.IsCancellationRequested)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync().WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            // Every request is a sign of life, not only the heartbeat: a developer
            // reading an analysis for a minute without clicking is still looking at it.
            Lifetime.Beat();

            _ = Task.Run(() => Dispatch(router, context), CancellationToken.None);
        }
    }

    private Timer StartWatchdog(CancellationTokenSource stopping) =>
        new(_ =>
            {
                if (Lifetime.ShouldStop(DateTimeOffset.UtcNow))
                {
                    stopping.Cancel();
                }
            },
            null,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(2));

    private static void Dispatch(Router router, HttpListenerContext context)
    {
        try
        {
            router.Handle(context);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // A handler that throws must not take the host with it — the developer is
            // mid-incident and losing the window would be the second failure of their
            // afternoon. The message is deliberately generic: the exception may carry a
            // path, and the caller may not be the interface.
            ResponseWriter.Send(context.Response, HandlerResponse.Error(500, "the interface could not complete that request."));
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();

        try
        {
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        _stopping.Dispose();
    }
}
