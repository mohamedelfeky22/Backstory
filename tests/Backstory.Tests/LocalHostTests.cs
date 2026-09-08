using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>Where the host listens, and what it does when it cannot.</summary>
/// <remarks>
/// One address, and it is loopback. The distance between <c>127.0.0.1</c> and
/// <c>0.0.0.0</c> is one character and the whole of AC-14 — the second would put a
/// program that reads a developer's source, their Git history and their uncommitted
/// work on every interface of their machine, reachable from the coffee shop's network.
/// <para>
/// Asserted on the binding rather than by connecting to it: the test project is banned
/// from opening a socket, and rightly so. What can be checked without one is the thing
/// that actually decides the answer.
/// </para>
/// </remarks>
[Collection(ExclusiveCollection.Name)]
public sealed class LocalHostTests
{
    [Fact]
    public void ItBindsLoopbackAndNothingElse()
    {
        using var host = new LocalHost();

        var prefix = Assert.Single(host.Prefixes);
        Assert.Equal($"http://127.0.0.1:{host.Port}/", prefix);
    }

    /// <summary>The bindings that would expose it, named so the test says what it means.</summary>
    [Fact]
    public void ItIsUnreachableOnTheMachinesRealAddress()
    {
        using var host = new LocalHost();

        string[] exposed = ["0.0.0.0", "+", "*", "[::]", Environment.MachineName];

        foreach (var prefix in host.Prefixes)
        {
            foreach (var wildcard in exposed)
            {
                Assert.DoesNotContain(wildcard, prefix, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>The origin and the port are the same fact, and the guard compares both.</summary>
    [Fact]
    public void TheOriginMatchesThePortItBound()
    {
        using var host = new LocalHost();

        Assert.Equal($"http://127.0.0.1:{host.Port}", host.Origin);
        Assert.Equal($"http://127.0.0.1:{host.Port}/", host.Url);
    }

    /// <summary>
    /// A second copy takes the next port rather than failing.
    /// </summary>
    /// <remarks>
    /// <c>HttpListener</c> needs a concrete prefix, so it cannot ask the operating
    /// system for any free port the way Kestrel can. A developer running two projects
    /// at once is ordinary, and so is a copy that has not finished shutting down.
    /// </remarks>
    [Fact]
    public void ASecondHostTakesADifferentPort()
    {
        using var first = new LocalHost();
        using var second = new LocalHost();

        Assert.NotEqual(first.Port, second.Port);
        Assert.True(second.Port > first.Port, "ports are tried in order, so the second is above the first.");
    }

    /// <summary>Each run gets its own secret.</summary>
    [Fact]
    public void EachHostHasItsOwnSessionToken()
    {
        using var first = new LocalHost();
        using var second = new LocalHost();

        Assert.NotEqual(first.Token.Value, second.Token.Value);
        Assert.Equal(64, first.Token.Value.Length);
    }

    /// <summary>
    /// When every port is taken it says so, in a sentence, rather than hanging or
    /// throwing something from the network stack.
    /// </summary>
    /// <remarks>
    /// Holding ten ports to prove it is heavy, and it is the only way to reach the
    /// branch. The alternative — trusting that the loop's failure path works — is how
    /// a developer with a stale copy running gets an unhandled
    /// <c>HttpListenerException</c> instead of a sentence telling them what to do.
    /// </remarks>
    [Fact]
    public void WhenEveryPortIsTakenItSaysSo()
    {
        var held = new List<LocalHost>();

        try
        {
            for (var i = 0; i < 10; i++)
            {
                held.Add(new LocalHost());
            }

            var refused = Assert.Throws<LocalHostException>(() => new LocalHost());

            Assert.Contains("no free port", refused.Message, StringComparison.Ordinal);
            Assert.Contains("already be running", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            foreach (var host in held)
            {
                host.Dispose();
            }
        }
    }

    /// <summary>Disposing frees the port for the next run.</summary>
    /// <remarks>
    /// The host exits when the developer closes the tab, and the next thing that
    /// happens is usually them starting it again. A port left held would make the
    /// second run answer on a different address than the one they just bookmarked.
    /// </remarks>
    [Fact]
    public void DisposingReleasesThePort()
    {
        int port;

        using (var first = new LocalHost())
        {
            port = first.Port;
        }

        using var second = new LocalHost();
        Assert.Equal(port, second.Port);
    }
}
