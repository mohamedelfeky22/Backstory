namespace Backstory.Resolution;

/// <summary>Why a source read produced what it did.</summary>
/// <remarks>
/// Exists so the caller can tell "this file is too big to show" from "this file
/// could not be opened". They are different facts about the developer's project and
/// deserve different reporting: FR-027 requires a cap that fires to say so, and
/// reporting an oversize file as unreadable is exactly the silent, mislabelled
/// truncation Principle VII forbids.
/// </remarks>
public enum SourceReadOutcome
{
    /// <summary>A window was read.</summary>
    Read,

    /// <summary>
    /// The file exceeded the size cap. The frame stays resolved -- the path and line
    /// are still true and still useful -- but no source is shown.
    /// </summary>
    TooLarge,

    /// <summary>The file could not be opened at all.</summary>
    Unreadable,
}
