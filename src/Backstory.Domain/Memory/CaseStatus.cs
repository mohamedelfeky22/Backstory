using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Where a case stands. Build Spec Section 10.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CaseStatus>))]
public enum CaseStatus
{
    [JsonStringEnumMemberName("new")] New,
    [JsonStringEnumMemberName("analysed")] Analysed,
    [JsonStringEnumMemberName("sent")] Sent,
    [JsonStringEnumMemberName("solved")] Solved,
    [JsonStringEnumMemberName("discarded")] Discarded,
}
