namespace Backstory.Agent;

/// <summary>What a line of agent output appears to be.</summary>
public enum ActivityKind
{
    /// <summary>Everything the classifier does not recognise. The common case, by design.</summary>
    Line,

    /// <summary>A line that is a bare path, or begins with a reading verb and names one.</summary>
    Read,

    /// <summary>A line that begins with a writing verb and names a path.</summary>
    Edit,

    /// <summary>A line that looks like a shell command the agent is proposing or running.</summary>
    Command,

    /// <summary>A unified-diff hunk header or a +/- line.</summary>
    Diff,
}

/// <summary>One rendered row.</summary>
public readonly record struct Activity(ActivityKind Kind, string Text);

/// <summary>Turns agent output into labelled rows, without understanding it.</summary>
/// <remarks>
/// Build Spec Section 6.3 asks for "tool calls and file reads shown as compact labelled
/// rows rather than raw text", and the tempting reading of that is something that
/// understands agent output. It must not be.
/// <para>
/// This recognises a small, fixed set of line shapes and <b>falls through to a plain line
/// for everything else</b>. It never infers meaning, never scores, never summarises, and
/// it produces identical output for identical input. That is the same standing as the
/// ranking signals — scored from a fixed set, never reasoned about — which is what
/// Principle I permits.
/// </para>
/// <para>
/// The raw toggle beside it is what makes this acceptable rather than merely defensible.
/// If the classifier gets it wrong the developer sees exactly what the agent wrote: a
/// mis-labelled row is cosmetic, and Principle VII's falsifiability applies to rendering
/// as much as to ranking.
/// </para>
/// </remarks>
public static class OutputClassifier
{
    private static readonly string[] ReadVerbs = ["read", "reading", "opened", "opening", "looking at", "cat"];
    private static readonly string[] EditVerbs = ["edit", "editing", "wrote", "writing", "created", "creating", "updated", "updating", "patched"];
    private static readonly string[] CommandLeaders = ["$", ">", "running", "run:", "exec", "bash", "sh -c"];

    /// <summary>Classifies one line. Pure, total, and deterministic.</summary>
    public static Activity Classify(string line)
    {
        var trimmed = line.TrimStart();

        if (trimmed.Length == 0)
        {
            return new Activity(ActivityKind.Line, line);
        }

        // Diff first: a '+' or '-' line inside a patch would otherwise read as prose,
        // and a hunk header is unmistakable.
        if (trimmed.StartsWith("@@", StringComparison.Ordinal) ||
            trimmed.StartsWith("+++", StringComparison.Ordinal) ||
            trimmed.StartsWith("---", StringComparison.Ordinal))
        {
            return new Activity(ActivityKind.Diff, line);
        }

        if (StartsWithAny(trimmed, CommandLeaders))
        {
            return new Activity(ActivityKind.Command, line);
        }

        if (StartsWithAny(trimmed, EditVerbs) && LooksLikeAPath(trimmed))
        {
            return new Activity(ActivityKind.Edit, line);
        }

        if (StartsWithAny(trimmed, ReadVerbs) && LooksLikeAPath(trimmed))
        {
            return new Activity(ActivityKind.Read, line);
        }

        // Everything else is a line. This is the branch that runs most of the time, and
        // it is the branch that keeps the classifier honest.
        return new Activity(ActivityKind.Line, line);
    }

    private static bool StartsWithAny(string text, string[] leaders)
    {
        foreach (var leader in leaders)
        {
            if (text.StartsWith(leader, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the line mentions something path-shaped.
    /// </summary>
    /// <remarks>
    /// Deliberately crude: a separator and an extension. A cleverer test would start
    /// making claims about the filesystem, and this classifier is not allowed to know
    /// anything.
    /// </remarks>
    private static bool LooksLikeAPath(string text) =>
        (text.Contains('/') || text.Contains('\\')) && text.Contains('.');
}
