namespace Backstory.Agent;

/// <summary>Takes the agent's own closing words out of its output.</summary>
/// <remarks>
/// Section 6.4 wants "the agent's explanation, extracted from its final output" — and
/// <i>extracted</i> is the operative word. Summarising it would need the intelligence
/// Principle I forbids, and paraphrasing it would put words in the agent's mouth on a
/// screen whose whole argument is that the developer can check what it says.
/// <para>
/// So the rule is positional and deterministic: agents end with their answer. Take the
/// trailing run of lines that the classifier does not consider activity, cap it, and quote
/// it. When the rule finds nothing, say there is no explanation rather than presenting the
/// last few lines of a build log as one.
/// </para>
/// <para>
/// <b>What comes out is still untrusted captured text.</b> It renders through
/// <c>render/text.js</c> like a stack trace, and if it reaches a later brief it goes
/// inside the boundary. An agent's output is not more trustworthy than a pasted error; it
/// is text that arrived from a program.
/// </para>
/// </remarks>
public static class ExplanationExtractor
{
    /// <summary>Longer than this and it is a transcript, not an explanation.</summary>
    public const int MaxChars = 4000;

    /// <summary>How many trailing lines are considered at all.</summary>
    private const int MaxLines = 60;

    public static string? Extract(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var lines = output.ReplaceLineEndings("\n").Split('\n');
        var end = lines.Length;

        // Trailing blank lines are not the explanation.
        while (end > 0 && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }

        if (end == 0)
        {
            return null;
        }

        var start = end;
        var floor = Math.Max(0, end - MaxLines);

        while (start > floor)
        {
            var line = lines[start - 1];

            // Stop at the last thing that was activity rather than prose. What follows
            // it is what the agent said when it had finished working.
            if (OutputClassifier.Classify(line).Kind != ActivityKind.Line)
            {
                break;
            }

            start--;
        }

        var prose = string.Join('\n', lines[start..end]).Trim();

        if (prose.Length == 0)
        {
            return null;
        }

        return prose.Length > MaxChars ? prose[^MaxChars..] : prose;
    }
}
