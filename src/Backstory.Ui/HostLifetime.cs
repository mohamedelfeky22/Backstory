namespace Backstory.Ui;

/// <summary>Keeps the host alive exactly as long as somebody is looking at it.</summary>
/// <remarks>
/// <b>This type exists solely to satisfy Principle IV, and must not be removed as
/// pointless complexity.</b> Without it the obvious implementation is a server that
/// runs until it is killed — which is a daemon by another name, and the one thing the
/// constitution rules out first: *"Nothing runs when the application is closed. If a
/// feature requires something to be running when the developer is not looking, it is
/// not V1."*
/// <para>
/// A command-line tool ends when its command ends. A tool that serves a screen has no
/// such moment, so the screen provides one: the interface sends a heartbeat while it is
/// open, and closing the tab stops them.
/// </para>
/// <para>
/// Two different waits, because "nobody has looked yet" is not "nobody is looking any
/// more". Before the first heartbeat the host waits patiently — the developer is still
/// finding the URL. After it, a short grace is enough, and a laptop that sleeps for
/// longer than the grace period is a developer who has stopped looking.
/// </para>
/// </remarks>
public sealed class HostLifetime
{
    /// <summary>How long to wait for anyone to arrive at all.</summary>
    public static readonly TimeSpan UntilFirstClient = TimeSpan.FromMinutes(5);

    /// <summary>How long after the last heartbeat before the host gives up.</summary>
    public static readonly TimeSpan AfterLastClient = TimeSpan.FromSeconds(20);

    private readonly TimeSpan _untilFirst;
    private readonly TimeSpan _afterLast;

    private long _lastBeatTicks;
    private bool _everSeen;

    public HostLifetime()
        : this(UntilFirstClient, AfterLastClient)
    {
    }

    /// <summary>The seam the tests use: the same logic on a scale they can wait for.</summary>
    public HostLifetime(TimeSpan untilFirstClient, TimeSpan afterLastClient)
    {
        _untilFirst = untilFirstClient;
        _afterLast = afterLastClient;
        _lastBeatTicks = DateTimeOffset.UtcNow.UtcTicks;
    }

    /// <summary>The interface calling in. Every request counts, not only the heartbeat.</summary>
    public void Beat()
    {
        _everSeen = true;
        Interlocked.Exchange(ref _lastBeatTicks, DateTimeOffset.UtcNow.UtcTicks);
    }

    /// <summary>Whether the developer has stopped looking.</summary>
    public bool ShouldStop(DateTimeOffset now)
    {
        var since = now - new DateTimeOffset(Interlocked.Read(ref _lastBeatTicks), TimeSpan.Zero);

        return since > (_everSeen ? _afterLast : _untilFirst);
    }
}
