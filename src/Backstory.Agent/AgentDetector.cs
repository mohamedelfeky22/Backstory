using Backstory.Domain;

namespace Backstory.Agent;

/// <summary>An agent command that is actually present on this machine.</summary>
/// <remarks>
/// Carries the preset invocation as well as the name, so that choosing a detected agent
/// configures something that works in one click rather than leaving the developer to
/// guess its flags. It is still a <i>preset</i>: it is stored only when they choose it,
/// and it is theirs to edit afterwards.
/// </remarks>
public readonly record struct DetectedAgent(string Label, string Command, IReadOnlyList<string> Args, bool Stdin);

/// <summary>Looks for known agent commands on PATH. Reports; never configures.</summary>
/// <remarks>
/// Section 3.1 asks the developer which agent they use "from a list of detected CLIs on
/// the machine, with a manual option". This produces that list and stops there — nothing
/// is configured automatically, because a profile Backstory chose is a profile the
/// developer did not.
/// <para>
/// <b>The preset list is a convenience, not a decision.</b> Build Spec Section 15's third
/// open question — which agent CLIs ship with built-in presets — is still open, and
/// detection plus a manual option is what keeps that from blocking the week. Being wrong
/// about an entry costs a developer one configuration step, not the feature.
/// </para>
/// <para>
/// <b>The Ollama entry is the whole of "local model support".</b> It starts a program
/// that happens to run a model locally. Backstory does not speak Ollama's protocol, does
/// not enumerate its models, and cannot open a connection to it — a request to a server
/// on this machine is still a request, which Principle III bans without a loopback
/// exception.
/// </para>
/// </remarks>
public static class AgentDetector
{
    /// <summary>The commands looked for, and what to call them.</summary>
    private static readonly (string Label, string Command, string[] Args, bool Stdin)[] Presets =
    [
        ("Claude Code", "claude", ["-p"], true),
        ("Codex", "codex", ["exec"], true),
        ("Gemini CLI", "gemini", ["-p"], true),
        ("Aider", "aider", ["--message"], false),
        ("Ollama", "ollama", ["run", "llama3"], true),
    ];

    /// <summary>Which of the known commands resolve on this machine.</summary>
    public static IReadOnlyList<DetectedAgent> Detect()
    {
        var found = new List<DetectedAgent>();

        foreach (var (label, command, args, stdin) in Presets)
        {
            if (Resolve(command) is not null)
            {
                found.Add(new DetectedAgent(label, command, args, stdin));
            }
        }

        return found;
    }

    /// <summary>The preset profile for a detected command, ready to be confirmed.</summary>
    public static AgentProfile? PresetFor(string command)
    {
        foreach (var (label, name, args, stdin) in Presets)
        {
            if (string.Equals(name, command, StringComparison.OrdinalIgnoreCase))
            {
                return new AgentProfile { Label = label, Command = name, Args = args, Stdin = stdin };
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a command can be found, the way a shell would find it.
    /// </summary>
    /// <remarks>
    /// An absolute path is checked directly; a bare name is looked for on PATH with each
    /// of PATHEXT's extensions on Windows. This is a filesystem read, not an execution —
    /// nothing is run to find out whether it exists, because "run it with --version to
    /// see if it is there" would be executing a command Backstory chose.
    /// </remarks>
    public static string? Resolve(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        try
        {
            if (Path.IsPathRooted(command))
            {
                return File.Exists(command) ? command : null;
            }

            var extensions = OperatingSystem.IsWindows()
                ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
                : [string.Empty];

            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var extension in extensions)
                {
                    var candidate = Path.Combine(directory.Trim(), command + extension);

                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // An unreadable PATH entry is not a reason to fail the question.
        }

        return null;
    }
}
