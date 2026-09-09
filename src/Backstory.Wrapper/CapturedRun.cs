namespace Backstory.Wrapper;

/// <summary>What a wrapped command left behind.</summary>
/// <remarks>
/// The exit code is the command's own and is passed through untouched: a developer's
/// script that checks it must not learn that Backstory was in the way.
/// <para>
/// <see cref="Output"/> is empty on success. Section 4.2 requires the wrapper to be
/// transparent when the command works, and that is not an optimisation — it is what makes
/// it safe to put in front of a command somebody runs fifty times a day.
/// </para>
/// </remarks>
public readonly record struct CapturedRun(int ExitCode, string Output, bool Truncated)
{
    public bool Failed => ExitCode != 0;
}
