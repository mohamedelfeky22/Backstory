using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>What a finished run is shown as: a result, not a transcript.</summary>
/// <remarks>
/// Section 6.4's design goal is that a developer who did not watch the agent work can read
/// this and understand both what was wrong and what changed, in under a minute.
/// <para>
/// <b>Derived, never a second store of the truth.</b> It is composed from the run and the
/// working tree; the record of what was sent and what came back lives in the store, and
/// this is a way of reading it. A second stored description would be a second thing to
/// keep in step.
/// </para>
/// <para>
/// Its wire shape is <c>contracts/solution.schema.json</c>, evaluated by
/// <c>JsonContractTests</c> exactly as the analysis document is. Adding a property means
/// editing that file in the same change.
/// </para>
/// </remarks>
public sealed record SolutionDocument
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = 1;

    /// <summary>The case this run belongs to. The analysis is fetched separately.</summary>
    [JsonPropertyName("case_id")]
    public required long CaseId { get; init; }

    [JsonPropertyName("run")]
    public required SolutionRun Run { get; init; }

    /// <summary>
    /// One line: what was wrong, and what was done.
    /// </summary>
    /// <remarks>
    /// Composed by Backstory from facts it holds — the error type, the outcome, the count
    /// of changed files — and never from the agent's prose, which would need the
    /// intelligence Principle I forbids.
    /// </remarks>
    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    [JsonPropertyName("changed_files")]
    public IReadOnlyList<ChangedFile> ChangedFiles { get; init; } = [];

    /// <summary>
    /// The agent's own closing words, extracted and quoted. Null when there were none.
    /// </summary>
    /// <remarks>
    /// Untrusted captured text: it arrived from a program, and a program's output is not
    /// more trustworthy than a pasted stack trace.
    /// </remarks>
    [JsonPropertyName("explanation")]
    public string? Explanation { get; init; }

    [JsonPropertyName("notices")]
    public IReadOnlyList<SolutionNotice> Notices { get; init; } = [];
}
