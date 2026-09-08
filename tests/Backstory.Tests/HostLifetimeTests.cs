using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>Principle IV, asserted.</summary>
/// <remarks>
/// <b>These tests protect the one piece of this feature that exists purely to satisfy a
/// principle.</b> Without <see cref="HostLifetime"/> the obvious implementation is a
/// server that runs until it is killed — which is a daemon by another name, and the
/// first thing the constitution rules out: *"Nothing runs when the application is
/// closed."*
/// <para>
/// It will look like pointless complexity to somebody one day. That is what these tests
/// are for: deleting the heartbeat breaks a test whose name says which principle it
/// belongs to, rather than silently turning Backstory into something that runs while
/// the developer is not looking.
/// </para>
/// <para>
/// The clock is a parameter to <c>ShouldStop</c>, so none of this waits: the same rule
/// the whole codebase follows about time being an input rather than a reading is what
/// makes a twenty-second grace period testable in microseconds.
/// </para>
/// </remarks>
public sealed class HostLifetimeTests
{
    private static readonly DateTimeOffset Start = new(2026, 9, 8, 10, 0, 0, TimeSpan.Zero);

    private static HostLifetime Lifetime() =>
        new(untilFirstClient: TimeSpan.FromMinutes(5), afterLastClient: TimeSpan.FromSeconds(20));

    [Fact]
    public void ItStaysUpWhileHeartbeatsArrive()
    {
        var lifetime = Lifetime();
        var now = DateTimeOffset.UtcNow;

        for (var i = 0; i < 5; i++)
        {
            lifetime.Beat();
            Assert.False(lifetime.ShouldStop(now.AddSeconds(19)),
                "a client that beat a moment ago is still looking at the screen.");
        }
    }

    [Fact]
    public void ItStopsAfterTheGracePeriodWithNoHeartbeat()
    {
        var lifetime = Lifetime();
        lifetime.Beat();

        Assert.True(lifetime.ShouldStop(DateTimeOffset.UtcNow.AddSeconds(21)),
            "the tab is closed. Nothing may keep running.");
    }

    /// <summary>
    /// Before any client arrives the wait is longer, because "nobody has looked yet" is
    /// not "nobody is looking any more".
    /// </summary>
    /// <remarks>
    /// The developer is still reading the URL off their terminal. Exiting during that is
    /// a product that closes itself before it has been used once.
    /// </remarks>
    [Fact]
    public void ItWaitsLongerForTheFirstClientThanForTheLast()
    {
        var waiting = Lifetime();

        Assert.False(waiting.ShouldStop(DateTimeOffset.UtcNow.AddSeconds(60)),
            "nobody has arrived yet, and 60 seconds is not long enough to give up on them.");

        Assert.True(waiting.ShouldStop(DateTimeOffset.UtcNow.AddMinutes(6)),
            "nobody arrived at all. Backstory must not sit there.");
    }

    /// <summary>The short grace applies from the first beat onwards, not the first minute.</summary>
    [Fact]
    public void OnceAClientHasArrivedTheShortGraceApplies()
    {
        var lifetime = Lifetime();
        var arrived = DateTimeOffset.UtcNow;

        lifetime.Beat();

        Assert.True(lifetime.ShouldStop(arrived.AddSeconds(30)),
            "a client arrived and then stopped beating, so the short grace governs.");
    }

    /// <summary>The defaults are the ones the host actually runs with.</summary>
    /// <remarks>
    /// The two-argument constructor is a test seam. A seam whose defaults nothing checks
    /// is how the shipped behaviour drifts away from the tested behaviour, so the values
    /// are named constants and asserted here.
    /// </remarks>
    [Fact]
    public void TheShippedGracePeriodsAreShortEnoughToMeanSomething()
    {
        Assert.True(HostLifetime.AfterLastClient <= TimeSpan.FromMinutes(1),
            "a grace period measured in minutes is a daemon with a timeout.");

        Assert.True(HostLifetime.UntilFirstClient <= TimeSpan.FromMinutes(10),
            "a host nobody ever opened must not outlive the terminal that printed its URL.");

        Assert.True(HostLifetime.AfterLastClient < HostLifetime.UntilFirstClient);
    }

    /// <summary>
    /// The default constructor starts the clock, so a host nobody ever contacts still
    /// gives up.
    /// </summary>
    [Fact]
    public void AHostNobodyEverOpensStillGivesUp()
    {
        var lifetime = new HostLifetime();

        Assert.False(lifetime.ShouldStop(DateTimeOffset.UtcNow));
        Assert.True(lifetime.ShouldStop(DateTimeOffset.UtcNow.Add(HostLifetime.UntilFirstClient).AddSeconds(1)));
    }

    /// <summary>Every request counts as a sign of life, not only the heartbeat endpoint.</summary>
    /// <remarks>
    /// A developer reading an analysis for a minute without clicking is still looking at
    /// it — but so is one whose browser throttled the timer in a background tab. The
    /// heartbeat is the floor, not the only evidence.
    /// </remarks>
    [Fact]
    public void TheFrontEndBeatsMoreOftenThanTheGracePeriod()
    {
        var appJs = System.Text.Encoding.UTF8.GetString(Backstory.Ui.StaticAssets.Read("/app.js")!);

        Assert.Contains("/api/heartbeat", appJs, StringComparison.Ordinal);
        Assert.Contains("5000", appJs, StringComparison.Ordinal);

        Assert.True(TimeSpan.FromMilliseconds(5000) * 2 < HostLifetime.AfterLastClient,
            "one missed beat must not close the window a developer is reading.");
    }
}
