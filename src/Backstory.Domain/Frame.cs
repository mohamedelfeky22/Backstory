using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>
/// One entry in a stack trace, and the centre of gravity of the analysis.
/// </summary>
/// <remarks>
/// The invariant that matters: ResolvedPath and UnresolvedReason are mutually
/// exclusive and jointly exhaustive. Exactly one is set on every frame.
/// <para>
/// It is held structurally rather than by convention. The record is immutable and
/// the only ways to set either field are <see cref="AsResolved"/> and
/// <see cref="AsUnresolved"/>, each of which clears the other. There is no code path
/// that can set both or neither.
/// </para>
/// </remarks>
public sealed record Frame
{
    /// <summary>Position in the trace, preserving input order (FR-006).</summary>
    [JsonPropertyName("ordinal")]
    public required int Ordinal { get; init; }

    /// <summary>The original line, verbatim (FR-008).</summary>
    [JsonPropertyName("raw")]
    public required string Raw { get; init; }

    /// <summary>
    /// The readable declaring symbol, demangled where the compiler generated the
    /// name (FR-007).
    /// </summary>
    [JsonPropertyName("symbol")]
    public required string Symbol { get; init; }

    /// <summary>Pre-demangling form, kept so demangling stays checkable.</summary>
    [JsonPropertyName("raw_symbol")]
    public required string RawSymbol { get; init; }

    /// <summary>
    /// The path exactly as it appeared in the trace, which may be an absolute path
    /// from a machine that no longer exists.
    /// </summary>
    [JsonPropertyName("file_ref")]
    public string? FileRef { get; init; }

    [JsonPropertyName("line")]
    public int? Line { get; init; }

    /// <summary>The absolute path on this machine, once mapped.</summary>
    [JsonPropertyName("resolved_path")]
    public string? ResolvedPath { get; private init; }

    /// <summary>
    /// Derived: true if and only if ResolvedPath is set. Never assigned
    /// independently - resolution is the classifier, which keeps one source of truth
    /// with the Build Spec 5.1 ranking signal.
    /// </summary>
    [JsonPropertyName("is_user_code")]
    public bool IsUserCode { get; private init; }

    /// <summary>Set if and only if ResolvedPath is null.</summary>
    [JsonPropertyName("unresolved_reason")]
    public UnresolvedReason? UnresolvedReason { get; private init; }

    [JsonIgnore]
    public bool Resolved => ResolvedPath is not null;

    /// <summary>Returns this frame mapped to <paramref name="absolutePath"/>.</summary>
    public Frame AsResolved(string absolutePath) => this with
    {
        ResolvedPath = absolutePath,
        UnresolvedReason = null,
        IsUserCode = true,
    };

    /// <summary>Returns this frame marked unresolved, with the reason why.</summary>
    public Frame AsUnresolved(UnresolvedReason reason) => this with
    {
        ResolvedPath = null,
        UnresolvedReason = reason,
        IsUserCode = false,
    };

    /// <summary>
    /// Checks the frame invariant. A violation is a programmer error rather than bad
    /// input, so callers treat a non-null result as a bug.
    /// </summary>
    public string? Validate()
    {
        if (ResolvedPath is not null && UnresolvedReason is not null)
        {
            return $"frame {Ordinal}: both resolved_path and unresolved_reason are set";
        }

        if (ResolvedPath is null && UnresolvedReason is null)
        {
            return $"frame {Ordinal}: neither resolved_path nor unresolved_reason is set";
        }

        if (Resolved != IsUserCode)
        {
            return $"frame {Ordinal}: is_user_code disagrees with resolution";
        }

        return null;
    }
}
