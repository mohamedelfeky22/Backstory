using System.Text;

namespace Backstory.Agent;

/// <summary>Removes terminal control sequences from an agent's output as it arrives.</summary>
/// <remarks>
/// FR-016 requires terminal control sequences removed before agent output is displayed, and
/// US1 scenario 5 says the panel shows readable text with no escape sequences and no broken
/// characters. Test-runner output is full of colour codes, so this is the common case rather
/// than an exotic one.
/// <para>
/// <b>Stripped here, on the way in, rather than in the browser.</b> Interpreting escape
/// sequences is what created every terminal-emulation vulnerability in the genre, and the
/// analysis path already made the same decision for pasted output in Week 3 (research R4).
/// The consequence is worth stating plainly: the raw toggle shows the agent's output
/// <i>unclassified</i>, not <i>uncleaned</i>. Nothing downstream of this filter has ever
/// seen an escape byte, which is the property that makes the rendering safe to reason about.
/// </para>
/// <para>
/// <b>Stateful, because a sequence can straddle a read.</b> Output arrives in whatever
/// chunks the pipe delivers, and a 4 KB boundary falls inside an escape sequence often
/// enough to matter. A stateless per-chunk strip would leak the tail of a split sequence
/// onto the screen — which is exactly the case a developer would hit once a week and never
/// be able to reproduce.
/// </para>
/// </remarks>
public sealed class ControlSequenceFilter
{
    private enum State
    {
        Text,

        /// <summary>Just saw ESC; the next character says what kind of sequence this is.</summary>
        AfterEscape,

        /// <summary>Inside CSI (ESC [ …): consume until a byte in 0x40–0x7E ends it.</summary>
        Csi,

        /// <summary>Inside OSC (ESC ] …): consume until BEL or ESC \.</summary>
        Osc,

        /// <summary>Saw ESC inside an OSC; a following backslash terminates it.</summary>
        OscEscape,
    }

    private State _state = State.Text;

    /// <summary>Filters one chunk, carrying any unfinished sequence into the next call.</summary>
    public string Filter(ReadOnlySpan<char> chunk)
    {
        var clean = new StringBuilder(chunk.Length);

        foreach (var c in chunk)
        {
            switch (_state)
            {
                case State.Text:
                    if (c == '')
                    {
                        _state = State.AfterEscape;
                    }
                    else if (c == '\r')
                    {
                        // A carriage return with no newline is a progress line rewriting
                        // itself. Dropping it turns a spinner into successive lines rather
                        // than a single unreadable one; keeping it would render as a stray
                        // character in a browser, which is neither.
                    }
                    else if (c is '\n' or '\t' || !char.IsControl(c))
                    {
                        clean.Append(c);
                    }

                    break;

                case State.AfterEscape:
                    _state = c switch
                    {
                        '[' => State.Csi,
                        ']' => State.Osc,

                        // A two-character sequence: ESC and one more. Both are consumed.
                        _ => State.Text,
                    };

                    break;

                case State.Csi:
                    // Parameter and intermediate bytes are 0x20–0x3F; the final byte is
                    // 0x40–0x7E and ends the sequence.
                    if (c is >= '@' and <= '~')
                    {
                        _state = State.Text;
                    }

                    break;

                case State.Osc:
                    if (c == '')
                    {
                        _state = State.Text;
                    }
                    else if (c == '')
                    {
                        _state = State.OscEscape;
                    }

                    break;

                case State.OscEscape:
                    // ESC \ terminates; anything else and we are still inside the string.
                    _state = c == '\\' ? State.Text : State.Osc;
                    break;
            }
        }

        return clean.ToString();
    }
}
