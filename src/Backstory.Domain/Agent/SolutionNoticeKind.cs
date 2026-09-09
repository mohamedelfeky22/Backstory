using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Every way a solution can be missing something, named.</summary>
/// <remarks>
/// Separate from <see cref="CapKind"/> on purpose: those are caps the analysis hit while
/// reading a developer's repository, and these are things a <i>run</i> did not produce.
/// Sharing one enum would put "the agent wrote no explanation" beside "the source window
/// was too large", and the placement rules for the two are nothing alike.
/// <para>
/// The rule they do share is the one that matters: every absence renders where the
/// missing content would have been, never as a count in a footer.
/// </para>
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<SolutionNoticeKind>))]
public enum SolutionNoticeKind
{
    /// <summary>Output fell out of the 2 MB retention bound.</summary>
    [JsonStringEnumMemberName("output_dropped")] OutputDropped,

    /// <summary>The run ended having changed nothing. A legitimate outcome.</summary>
    [JsonStringEnumMemberName("no_changes")] NoChanges,

    /// <summary>Nothing at the end of the output read as prose.</summary>
    [JsonStringEnumMemberName("no_explanation")] NoExplanation,

    /// <summary>Git could not describe the change.</summary>
    [JsonStringEnumMemberName("diff_unavailable")] DiffUnavailable,

    /// <summary>The change was too large to carry.</summary>
    [JsonStringEnumMemberName("diff_too_large")] DiffTooLarge,

    /// <summary>The run did not finish, so what is shown is partial.</summary>
    [JsonStringEnumMemberName("run_incomplete")] RunIncomplete,
}
