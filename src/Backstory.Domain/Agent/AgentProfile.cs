using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Everything Backstory knows about an agent: how to start a program.</summary>
/// <remarks>
/// It is a way to start a program — not a client, not a connection, and not a
/// description of a model. Principle V calls the agent profile "a command, arguments,
/// and a working directory", and this record is exactly that and nothing more.
/// <para>
/// <b>What it deliberately has no room for</b>: an endpoint, a URL, an API key, a model
/// identifier Backstory interprets, a timeout, or a retry count. Each is the first field
/// of a provider client, and this is the type where one would look reasonable. "Local
/// model support" means a profile whose <see cref="Command"/> happens to be
/// <c>ollama</c> — Backstory starts a program and reads what it prints. Asking a server
/// on this machine for a completion would be Principle III's banned request and
/// Principle I's banned inference at once, and neither has a loopback exception.
/// </para>
/// </remarks>
public sealed record AgentProfile
{
    /// <summary>The developer's own name for it. What the primary action says.</summary>
    [JsonPropertyName("label")]
    public required string Label { get; init; }

    /// <summary>
    /// An executable name resolved against PATH, or an absolute path. Never a shell
    /// string: no pipes, no <c>&amp;&amp;</c>, and no quoting for anyone to unpick.
    /// </summary>
    [JsonPropertyName("command")]
    public required string Command { get; init; }

    private readonly IReadOnlyList<string> _args = [];

    /// <summary>
    /// Passed to the process as an array, in order, exactly as given. May carry at most
    /// one <c>{brief}</c> or <c>{brief_path}</c> placeholder.
    /// </summary>
    /// <remarks>
    /// Normalised on the way in rather than defaulted, because a profile arrives from JSON
    /// and JSON can say <c>null</c> — or say nothing, which the serialiser is entitled to
    /// treat the same way. The type declares this list is never null; the setter is what
    /// makes that true instead of merely intended, and it is the difference between a
    /// profile with no arguments and a crash when one is saved.
    /// </remarks>
    [JsonPropertyName("args")]
    public IReadOnlyList<string> Args
    {
        get => _args;
        init => _args = value ?? [];
    }

    /// <summary>Where the agent runs. Defaults to the project root.</summary>
    [JsonPropertyName("cwd")]
    public string? Cwd { get; init; }

    /// <summary>
    /// Whether the brief goes to standard input. True by default, and the only delivery
    /// that does not put the brief where the machine's process list can read it.
    /// </summary>
    /// <remarks>
    /// A command-line argument is visible to anything running as the same user for the
    /// life of the run, and the brief is the densest single document of the developer's
    /// private context this product produces. Standard input also has no length limit,
    /// which the argument form does.
    /// </remarks>
    [JsonPropertyName("stdin")]
    public bool Stdin { get; init; } = true;
}
