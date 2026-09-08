using Backstory.Domain;

namespace Backstory.Memory;

/// <summary>What a case looks like on its way into the store.</summary>
public sealed record CaseRecord
{
    public required string ProjectRoot { get; init; }

    public required ErrorSignature Signature { get; init; }

    public required CaptureKind Kind { get; init; }

    public string? ErrorType { get; init; }

    /// <summary>Redacted before it reaches this record.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Redacted before it reaches this record.</summary>
    public string? RawInput { get; init; }

    public string? DetectedLanguage { get; init; }

    public string? BuildSystem { get; init; }

    /// <summary>The instant of the analysis. An input, never a clock read.</summary>
    public required DateTimeOffset At { get; init; }
}
