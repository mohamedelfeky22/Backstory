using System.Globalization;
using Backstory.Domain;

namespace Backstory.Memory;

/// <summary>How a value is written into the store, and read back out of it.</summary>
/// <remarks>
/// SQLite has no instant type and no notion of a canonical path, so both are text here.
/// Which text is a decision, and it is one decision rather than one per query: the same
/// project written twice under two spellings is two projects and a developer's history
/// silently halves, and an instant round-tripping through a local format would make the
/// store disagree with itself across a daylight-saving boundary.
/// <para>
/// This is shared by the writing side and the reading side, which is the reason it is a
/// type of its own rather than a private helper on either.
/// </para>
/// </remarks>
internal static class StoredValue
{
/// <summary>
/// Canonicalises a project root so the same checkout is one project.
/// </summary>
/// <remarks>
/// A trailing separator or a different case on Windows would otherwise create a
/// second project row, and the developer would lose their history for no visible
/// reason.
/// </remarks>
internal static string Normalise(string projectRoot) =>
    Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot))
        .ToLowerInvariant();

internal static string Format(DateTimeOffset at) =>
    at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

internal static DateTimeOffset ParseInstant(string text) =>
    DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
        ? at
        : default;

internal static CaseStatus ParseStatus(string text) => text switch
{
    "analysed" => CaseStatus.Analysed,
    "sent" => CaseStatus.Sent,
    "solved" => CaseStatus.Solved,
    "discarded" => CaseStatus.Discarded,
    _ => CaseStatus.New,
};

/// <summary>
/// The wire name of a run's outcome, written verbatim into <c>runs.outcome</c>.
/// </summary>
/// <remarks>
/// Spelled out rather than taken from <c>ToString()</c>, because the stored value is a
/// contract: <c>store-schema.sql</c> names these four, a developer may query them with
/// any SQLite client, and renaming the enum member should not silently rewrite what a
/// year of history means. The same reason JSON property names are mapped rather than
/// inferred.
/// </remarks>
internal static string Wire(RunOutcome outcome) => outcome switch
{
    RunOutcome.Completed => "completed",
    RunOutcome.Failed => "failed",
    RunOutcome.Stopped => "stopped",
    RunOutcome.FailedToStart => "failed_to_start",
    _ => "failed",
};

internal static RunOutcome? ParseOutcome(string? text) => text switch
{
    "completed" => RunOutcome.Completed,
    "failed" => RunOutcome.Failed,
    "stopped" => RunOutcome.Stopped,
    "failed_to_start" => RunOutcome.FailedToStart,
    _ => null,
};
}
