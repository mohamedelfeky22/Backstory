namespace Backstory.Domain;

/// <summary>Input bounds required by FR-027 and Principle VIII.</summary>
/// <remarks>
/// These live in the analysis pipeline rather than at the entrypoint, so every
/// caller - the CLI today, the desktop app in Week 3 - inherits them instead of
/// having to remember to reapply them.
/// </remarks>
public static class Limits
{
    public const int TotalInputBytes = 10 * 1024 * 1024;
    public const int LineLengthBytes = 4 * 1024;
    public const int FrameCount = 512;
    public const int WindowCount = 25;
    public const long FileSizeBytes = 5L * 1024 * 1024;

    /// <summary>Bounds how far an inner-exception chain is followed.</summary>
    public const int MaxErrorChainDepth = 16;

    /// <summary>Default source lines shown either side of the failing line.</summary>
    public const int DefaultContext = 10;
}
