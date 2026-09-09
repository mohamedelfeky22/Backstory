using Backstory.Agent;

namespace Backstory.Tests;

/// <summary>The 2 MB retention bound, and what a poll is told about what it missed.</summary>
/// <remarks>
/// FR-017 caps what is retained per run, and SC-016 measures the memory that cap protects.
/// The part worth testing is not the cap itself but the honesty around it: a client
/// polling from an offset that has fallen off the front is told how much it missed, so
/// the interface can render a notice where the missing output was rather than silently
/// resyncing. Every absence has a rendering.
/// </remarks>
public sealed class OutputBufferTests
{
    [Fact]
    public void APollReturnsWhatArrivedAfterItsOffset()
    {
        var buffer = new OutputBuffer();
        buffer.Append("hello ");
        buffer.Append("world");

        var first = buffer.Read(0);
        Assert.Equal("hello world", first.Text);
        Assert.Equal(11, first.Next);

        buffer.Append("!");

        var second = buffer.Read(first.Next);
        Assert.Equal("!", second.Text);
        Assert.Equal(0, second.DroppedBytes);
    }

    [Fact]
    public void APollAtTheEndReturnsNothingRatherThanRepeating()
    {
        var buffer = new OutputBuffer();
        buffer.Append("done");

        var window = buffer.Read(4);

        Assert.Equal(string.Empty, window.Text);
        Assert.Equal(4, window.Next);
    }

    /// <summary>Partial lines appear immediately — a spinner must not leave the panel blank.</summary>
    [Fact]
    public void OutputWithNoNewlineIsStillReadable()
    {
        var buffer = new OutputBuffer();
        buffer.Append("working");

        Assert.Equal("working", buffer.Read(0).Text);
    }

    [Fact]
    public void TheOldestOutputIsDiscardedWhenTheBoundIsReached()
    {
        var buffer = new OutputBuffer();

        buffer.Append(new string('a', OutputBuffer.MaxRetainedChars));
        buffer.Append("tail");

        var everything = buffer.Snapshot();

        Assert.Equal(OutputBuffer.MaxRetainedChars, everything.Length);
        Assert.EndsWith("tail", everything, StringComparison.Ordinal);
        Assert.Equal(4, buffer.DroppedChars);
    }

    /// <summary>
    /// A poll from an offset that no longer exists is told, not silently corrected.
    /// </summary>
    [Fact]
    public void APollBehindTheBufferIsToldHowMuchItMissed()
    {
        var buffer = new OutputBuffer();

        buffer.Append(new string('a', OutputBuffer.MaxRetainedChars));
        buffer.Append(new string('b', 100));

        var window = buffer.Read(0);

        Assert.Equal(100, window.DroppedBytes);
        Assert.Equal(100, window.From);
        Assert.Equal(OutputBuffer.MaxRetainedChars + 100, window.Next);
    }

    /// <summary>Two reader threads write here while the interface polls.</summary>
    [Fact]
    public void ConcurrentAppendsDoNotLoseAnything()
    {
        var buffer = new OutputBuffer();

        Parallel.For(0, 100, _ =>
        {
            for (var i = 0; i < 100; i++)
            {
                buffer.Append("x");
            }
        });

        Assert.Equal(10_000, buffer.TotalChars);
        Assert.Equal(10_000, buffer.Snapshot().Length);
    }
}
