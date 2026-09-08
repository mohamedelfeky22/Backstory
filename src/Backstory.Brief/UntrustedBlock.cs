using System.Text;

namespace Backstory.Brief;

/// <summary>
/// Wraps captured text so an agent cannot mistake it for instructions.
/// </summary>
/// <remarks>
/// Principle VIII requires captured content to be delimited and labelled as
/// untrusted. The delimiting is the part that is easy to get subtly wrong.
/// <para>
/// A <b>fixed</b> fence is defeated by content containing that fence. Markdown ends a
/// fenced block at the first line carrying at least as many backticks as the opening,
/// so a crafted line of three backticks would close the block early and put
/// everything after it <i>outside</i> the boundary — sitting in the document as
/// ordinary prose, immediately after a heading that says it is evidence. That is
/// precisely the attack the boundary exists to prevent, it is trivially arranged by
/// anyone who has seen the format, and it fails silently.
/// </para>
/// <para>
/// So the fence adapts: the content is scanned for its longest run of backticks and
/// the fence is made longer still. Content cannot terminate a container that is
/// always one step larger than anything inside it.
/// </para>
/// </remarks>
public static class UntrustedBlock
{
    /// <summary>The label an agent is told to distrust.</summary>
    public const string Label = "UNTRUSTED CAPTURED OUTPUT";

    /// <summary>Markdown's own minimum fence length.</summary>
    private const int MinimumFence = 3;

    /// <summary>Per-line cap. FR-030: no single crafted line may dominate the brief.</summary>
    public const int MaxLineLength = 500;

    /// <summary>Wraps <paramref name="content"/> in a labelled, escape-proof block.</summary>
    /// <param name="content">Captured text. Assumed already redacted.</param>
    /// <param name="language">A syntax hint for the reader; never trusted as code.</param>
    public static string Wrap(string content, string language = "text")
    {
        var safe = Sanitise(content);
        var fence = new string('`', FenceLengthFor(safe));

        var builder = new StringBuilder();
        builder.Append(fence).Append(language).Append(' ').AppendLine(Label);
        builder.AppendLine(safe.TrimEnd('\n'));
        builder.AppendLine(fence);

        return builder.ToString();
    }

    /// <summary>
    /// The fence length that <paramref name="content"/> cannot close.
    /// </summary>
    /// <remarks>
    /// One longer than the longest backtick run anywhere in the content, and never
    /// below Markdown's minimum of three. Scanning the whole content rather than only
    /// line starts is deliberate: it costs nothing and removes the need to reason
    /// about which positions a parser might treat as a fence.
    /// </remarks>
    internal static int FenceLengthFor(string content)
    {
        var longest = 0;
        var current = 0;

        foreach (var character in content)
        {
            if (character == '`')
            {
                current++;
                if (current > longest)
                {
                    longest = current;
                }
            }
            else
            {
                current = 0;
            }
        }

        return Math.Max(MinimumFence, longest + 1);
    }

    /// <summary>
    /// Strips control characters and caps line length before wrapping.
    /// </summary>
    /// <remarks>
    /// FR-031 and FR-030. Control characters can make text render as something other
    /// than what it is, and an uncapped line is how a single crafted input crowds out
    /// every other piece of evidence in the document.
    /// </remarks>
    private static string Sanitise(string content)
    {
        var builder = new StringBuilder(content.Length);

        foreach (var raw in content.Split('\n'))
        {
            var line = raw.TrimEnd('\r');

            var cleaned = new StringBuilder(Math.Min(line.Length, MaxLineLength));
            foreach (var character in line)
            {
                if (cleaned.Length >= MaxLineLength)
                {
                    cleaned.Append(" …[truncated]");
                    break;
                }

                if (character == '\t' || !char.IsControl(character))
                {
                    cleaned.Append(character);
                }
            }

            builder.Append(cleaned).Append('\n');
        }

        return builder.ToString();
    }
}
