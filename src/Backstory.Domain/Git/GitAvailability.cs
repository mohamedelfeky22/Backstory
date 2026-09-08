using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Why Git evidence is present or absent.</summary>
/// <remarks>
/// There is deliberately no value meaning "no evidence and no explanation". FR-006
/// and FR-007 require the absence of Git evidence to be stated rather than to look
/// like an empty result, because a developer who cannot tell "nothing changed" from
/// "we could not look" has been told nothing at all.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<GitAvailability>))]
public enum GitAvailability
{
    [JsonStringEnumMemberName("available")] Available,
    [JsonStringEnumMemberName("not_a_repository")] NotARepository,
    [JsonStringEnumMemberName("git_not_found")] GitNotFound,
    [JsonStringEnumMemberName("query_failed")] QueryFailed,
    [JsonStringEnumMemberName("timed_out")] TimedOut,
}
