using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>Who last changed the failing line.</summary>
public sealed record LineAttribution
{
    [JsonPropertyName("commit")]
    public required string Commit { get; init; }

    /// <summary>Redacted before display, like any other captured text.</summary>
    [JsonPropertyName("author")]
    public required string Author { get; init; }

    /// <summary>
    /// When the line was authored, or null when it is not committed.
    /// </summary>
    /// <remarks>
    /// Null rather than a timestamp because Git answers this question for an
    /// uncommitted line by reporting the clock: run the same analysis twice a second
    /// apart and it gives two different answers. That made an otherwise pure pipeline
    /// produce a different document every run, which the determinism test caught only
    /// once Git was switched on. A working-copy line has no authored time — saying so
    /// is both honest and the only stable answer.
    /// </remarks>
    [JsonPropertyName("authored_at")]
    public DateTimeOffset? AuthoredAt { get; init; }

    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    /// <summary>
    /// Git attributes an uncommitted line to the all-zero commit. Surfacing that as a
    /// fact is far more use to a developer than showing them a hash of zeroes.
    /// </summary>
    [JsonPropertyName("is_uncommitted")]
    public required bool IsUncommitted { get; init; }
}
