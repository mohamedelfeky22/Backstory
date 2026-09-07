using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Why a frame could not be mapped to a real file.</summary>
/// <remarks>
/// Every unresolved frame carries exactly one, so no frame can vanish without an
/// account of why (FR-013). Values are wire data and must stay snake_case exactly as
/// contracts/analysis-output.schema.json defines them.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<UnresolvedReason>))]
public enum UnresolvedReason
{
    /// <summary>No path or line in the trace - typically a build without debug symbols.</summary>
    [JsonStringEnumMemberName("no_file_info")] NoFileInfo,

    /// <summary>
    /// Several project files tied at the longest suffix match. Backstory refuses to
    /// guess: a wrong file that looks right sends the developer, and later the agent,
    /// to source that never ran.
    /// </summary>
    [JsonStringEnumMemberName("ambiguous")] Ambiguous,

    /// <summary>Filename absent from the index - framework or third-party code.</summary>
    [JsonStringEnumMemberName("not_in_project")] NotInProject,

    /// <summary>A path matched but could not be opened.</summary>
    [JsonStringEnumMemberName("file_unreadable")] FileUnreadable,
}
