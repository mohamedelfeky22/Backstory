namespace Backstory.Domain;

/// <summary>One block of text handed to Backstory.</summary>
/// <remarks>
/// Raw is retained in full so a developer can always check what was parsed against
/// what they supplied (FR-008). Cleaned has ANSI escapes and control characters
/// stripped (FR-009).
/// </remarks>
public sealed record CapturedOutput
{
    public required string Raw { get; init; }
    public required string Cleaned { get; init; }
    public required CaptureKind Kind { get; init; }
    public required IReadOnlyList<CapNotice> CapsApplied { get; init; }
}
