using Backstory.Domain;

namespace Backstory.Parsing;

/// <summary>Everything a parser extracted from captured output.</summary>
/// <param name="Error">The exception chain, or null for output carrying none.</param>
/// <param name="Frames">Frames in the order they appeared.</param>
/// <param name="Truncated">Whether the frame cap fired.</param>
public readonly record struct ParseOutcome(
    CapturedError? Error,
    IReadOnlyList<Frame> Frames,
    bool Truncated);
