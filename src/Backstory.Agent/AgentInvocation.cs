using Backstory.Domain;

namespace Backstory.Agent;

/// <summary>Why an invocation could not be built.</summary>
public enum InvocationProblem
{
    None,

    /// <summary>The profile carries more than one placeholder.</summary>
    TooManyPlaceholders,

    /// <summary>A {brief} argument would exceed the command line's limit.</summary>
    BriefTooLongForCommandLine,
}

/// <summary>A ready-to-start invocation: a program, an argument array, and a working directory.</summary>
public sealed record AgentInvocation
{
    public required string Command { get; init; }

    public required IReadOnlyList<string> Args { get; init; }

    public required string WorkingDirectory { get; init; }

    /// <summary>The brief, when it goes to standard input. Null when it went into an argument.</summary>
    public string? StandardInput { get; init; }

    /// <summary>
    /// Where the brief was written, offered to the agent as <c>BACKSTORY_BRIEF</c>.
    /// </summary>
    /// <remarks>
    /// <b>The path, never the brief itself.</b> An environment variable is inherited by
    /// every process the agent goes on to start, so putting the brief's <i>text</i> there
    /// would hand the developer's densest private document to every grandchild — a test
    /// runner, a package manager, whatever the agent shells out to. A path is a pointer to
    /// a file already sitting in the project the agent is working in.
    /// <para>
    /// Empty when no file could be written, in which case the variable is not set at all
    /// rather than set to nothing.
    /// </para>
    /// </remarks>
    public string BriefPath { get; init; } = string.Empty;

    public InvocationProblem Problem { get; init; }

    public bool Ok => Problem == InvocationProblem.None;
}

/// <summary>Turns a profile and a brief into exactly what will be executed.</summary>
/// <remarks>
/// <b>Substitution happens on the parsed argument array, never on a command line.</b> A
/// brief containing a quote, a newline or a semicolon cannot become a second argument or
/// a second command — the same property that protects <c>GitCommand</c> from a hostile
/// filename, and it matters more here, because a brief carries text a stranger may have
/// written.
/// <para>
/// <b>Nothing is added.</b> No flag, no reordering, no inference about what the configured
/// command is (FR-005). A builder that helpfully appends <c>--yes</c> has become a thing
/// that decides, and deciding belongs to the agent.
/// </para>
/// </remarks>
public static class AgentInvocationBuilder
{
    /// <summary>Where the brief goes when the profile asks for it in an argument.</summary>
    public const string BriefPlaceholder = "{brief}";

    /// <summary>Where the path to the written brief goes.</summary>
    public const string BriefPathPlaceholder = "{brief_path}";

    /// <summary>The project root substitution, and the only one permitted in a working directory.</summary>
    public const string ProjectRootPlaceholder = "{project_root}";

    /// <summary>
    /// Windows caps a command line at 32,767 characters. A 3,000-token brief is roughly
    /// 12,000, so the default budget is clear of it — but a raised budget plus a long
    /// path is not, and the failure must be a refusal rather than a truncation.
    /// </summary>
    public const int MaxCommandLineChars = 30_000;

    public static AgentInvocation Build(AgentProfile profile, string projectRoot, string brief, string briefPath)
    {
        var placeholders = profile.Args.Count(a =>
            a.Contains(BriefPlaceholder, StringComparison.Ordinal) ||
            a.Contains(BriefPathPlaceholder, StringComparison.Ordinal));

        var workingDirectory = string.IsNullOrWhiteSpace(profile.Cwd)
            ? projectRoot
            : profile.Cwd.Replace(ProjectRootPlaceholder, projectRoot, StringComparison.Ordinal);

        if (placeholders > 1)
        {
            return new AgentInvocation
            {
                Command = profile.Command,
                Args = [],
                WorkingDirectory = workingDirectory,
                BriefPath = briefPath,
                Problem = InvocationProblem.TooManyPlaceholders,
            };
        }

        var args = new List<string>(profile.Args.Count);
        var carriesBrief = false;

        foreach (var arg in profile.Args)
        {
            if (arg.Contains(BriefPlaceholder, StringComparison.Ordinal))
            {
                args.Add(arg.Replace(BriefPlaceholder, brief, StringComparison.Ordinal));
                carriesBrief = true;
            }
            else if (arg.Contains(BriefPathPlaceholder, StringComparison.Ordinal))
            {
                args.Add(arg.Replace(BriefPathPlaceholder, briefPath, StringComparison.Ordinal));
                carriesBrief = true;
            }
            else
            {
                args.Add(arg);
            }
        }

        // Truncation is the worse failure: a brief cut at an arbitrary byte still looks
        // like a brief, and the agent would act on it.
        if (args.Sum(a => a.Length + 1) > MaxCommandLineChars)
        {
            return new AgentInvocation
            {
                Command = profile.Command,
                Args = [],
                WorkingDirectory = workingDirectory,
                BriefPath = briefPath,
                Problem = InvocationProblem.BriefTooLongForCommandLine,
            };
        }

        return new AgentInvocation
        {
            Command = profile.Command,
            Args = args,
            WorkingDirectory = workingDirectory,
            BriefPath = briefPath,

            // Standard input unless an argument took the brief. It is the default because
            // a command-line argument is readable in the machine's process list for the
            // life of the run, and the brief is the densest single document of the
            // developer's private context this product produces.
            StandardInput = carriesBrief ? null : brief,
        };
    }
}
