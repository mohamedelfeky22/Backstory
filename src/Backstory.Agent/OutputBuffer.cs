using System.Text;

namespace Backstory.Agent;

/// <summary>What a poll gets back: the bytes after an offset, and what fell off the front.</summary>
public readonly record struct OutputWindow(string Text, long From, long Next, long DroppedBytes);

/// <summary>Holds an agent's output while it runs. Append-only, bounded, offset-addressable.</summary>
/// <remarks>
/// Two properties, and each answers a requirement rather than a preference.
/// <para>
/// <b>Bounded at 2 MB (FR-017).</b> An agent can print without limit — a model looping
/// over a file, a tool dumping a binary — and idle memory under 200 MB is a release
/// criterion. Roughly 20,000 lines, which is more than a real run produces and small
/// enough that a runaway one cannot move the number SC-016 measures. The oldest bytes go
/// first, and the count of what went is reported rather than hidden: a client polling
/// from an offset that has fallen off the front is <i>told</i>, so the interface can
/// render a notice where the missing output was instead of silently resyncing.
/// </para>
/// <para>
/// <b>Appended as bytes arrive, not by line.</b> Agents print spinners and progress
/// without a trailing newline, and a buffer that waited for one would leave the panel
/// blank exactly while the developer was watching. FR-015 is about the output being
/// visible while the process runs.
/// </para>
/// <para>
/// Thread-safe because the reader threads for stdout and stderr both write here while the
/// interface polls. A lock is enough: this is one process, one run, one user.
/// </para>
/// </remarks>
public sealed class OutputBuffer
{
    /// <summary>The retention bound of FR-017, in characters.</summary>
    public const int MaxRetainedChars = 2 * 1024 * 1024;

    private readonly StringBuilder _text = new();
    private readonly Lock _gate = new();

    /// <summary>How many characters have been discarded from the front.</summary>
    public long DroppedChars { get; private set; }

    /// <summary>Total characters ever appended, dropped or not. The end offset.</summary>
    public long TotalChars { get; private set; }

    /// <summary>Appends whatever arrived, trimming the front if the bound is reached.</summary>
    public void Append(ReadOnlySpan<char> chunk)
    {
        if (chunk.IsEmpty)
        {
            return;
        }

        lock (_gate)
        {
            _text.Append(chunk);
            TotalChars += chunk.Length;

            var excess = _text.Length - MaxRetainedChars;

            if (excess > 0)
            {
                _text.Remove(0, excess);
                DroppedChars += excess;
            }
        }
    }

    /// <summary>Everything appended since <paramref name="from"/>.</summary>
    /// <remarks>
    /// An offset behind what is still held is not an error and not silently corrected:
    /// the window comes back starting at the earliest offset that survives, and
    /// <see cref="OutputWindow.DroppedBytes"/> says how much the caller missed. Every
    /// absence has a rendering, and this is that rule applied to a stream.
    /// </remarks>
    public OutputWindow Read(long from)
    {
        lock (_gate)
        {
            var earliest = DroppedChars;
            var start = Math.Clamp(from, earliest, TotalChars);
            var missed = from < earliest ? earliest - from : 0;

            var offset = (int)(start - earliest);
            var length = _text.Length - offset;

            var text = length > 0 ? _text.ToString(offset, length) : string.Empty;

            return new OutputWindow(text, start, TotalChars, missed);
        }
    }

    /// <summary>Everything still held, for the run record.</summary>
    public string Snapshot()
    {
        lock (_gate)
        {
            return _text.ToString();
        }
    }
}
