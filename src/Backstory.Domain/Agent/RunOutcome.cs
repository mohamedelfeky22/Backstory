using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>How a run ended.</summary>
/// <remarks>
/// Four endings, and only one of them has an exit code. That is the whole reason this
/// exists as a stored value rather than being inferred: a null <c>exit_code</c> cannot
/// tell a run that never started from one the developer stopped, and overloading the
/// column with sentinels would make the store lie to anyone reading it with a SQLite
/// client — <c>-1</c> means something specific on their machine, and it would not be
/// this.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<RunOutcome>))]
public enum RunOutcome
{
    /// <summary>The process ran and exited zero.</summary>
    [JsonStringEnumMemberName("completed")] Completed,

    /// <summary>The process ran and exited non-zero. Still a result, and still shown.</summary>
    [JsonStringEnumMemberName("failed")] Failed,

    /// <summary>The developer pressed Stop, or the host exited under it.</summary>
    [JsonStringEnumMemberName("stopped")] Stopped,

    /// <summary>The command could not be started at all — usually uninstalled since.</summary>
    [JsonStringEnumMemberName("failed_to_start")] FailedToStart,
}
