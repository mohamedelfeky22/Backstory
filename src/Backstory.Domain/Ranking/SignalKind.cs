using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>The fixed signal set of Build Spec Section 5.1.</summary>
/// <remarks>
/// Closed by design. FR-013 forbids scoring from anything outside this set, so adding
/// a member is a specification change rather than an implementation detail. That is
/// the difference between a ranking a developer can argue with and a confidence value
/// they can only accept.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<SignalKind>))]
public enum SignalKind
{
    [JsonStringEnumMemberName("failing_line_in_working_diff")] FailingLineInWorkingDiff,
    [JsonStringEnumMemberName("solved_before_in_project")] SolvedBeforeInProject,
    [JsonStringEnumMemberName("resolves_into_project")] ResolvesIntoProject,
    [JsonStringEnumMemberName("file_has_uncommitted_changes")] FileHasUncommittedChanges,
    [JsonStringEnumMemberName("committed_within_24h")] CommittedWithin24Hours,
    [JsonStringEnumMemberName("dependency_changed_since_commit")] DependencyChangedSinceCommit,
}

/// <summary>The weight each signal contributes.</summary>
/// <remarks>
/// The numbers express Section 5.1's bands - very high, high, medium - and nothing
/// more. What must not drift is the ordering: a line-level match outranks a file-level
/// one, which outranks mere membership of the project. Writing the bands as
/// 100/50/25 keeps that ordering visible in the source and awkward to disturb by
/// accident.
/// </remarks>
public static class SignalWeights
{
    public const int VeryHigh = 100;
    public const int High = 50;
    public const int Medium = 25;

    public static int For(SignalKind kind) => kind switch
    {
        SignalKind.FailingLineInWorkingDiff => VeryHigh,
        SignalKind.SolvedBeforeInProject => VeryHigh,
        SignalKind.ResolvesIntoProject => High,
        SignalKind.FileHasUncommittedChanges => High,
        SignalKind.CommittedWithin24Hours => Medium,
        SignalKind.DependencyChangedSinceCommit => Medium,
        _ => 0,
    };
}
