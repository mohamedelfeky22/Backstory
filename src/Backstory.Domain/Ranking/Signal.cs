using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>One named reason a suspect scored. The unit of explanation.</summary>
public sealed record Signal
{
    [JsonPropertyName("kind")]
    public required SignalKind Kind { get; init; }

    /// <summary>
    /// Denormalised so a reader can check the total against the parts by eye, which
    /// is the point of showing signals at all.
    /// </summary>
    [JsonPropertyName("weight")]
    public required int Weight { get; init; }

    /// <summary>
    /// The human sentence: "you edited this line 6 minutes ago and haven't committed
    /// it". This is what Principle VII is actually asking for - something a developer
    /// can immediately agree or disagree with.
    /// </summary>
    [JsonPropertyName("detail")]
    public required string Detail { get; init; }

    /// <summary>Creates a signal with the weight its kind mandates.</summary>
    public static Signal Of(SignalKind kind, string detail) => new()
    {
        Kind = kind,
        Weight = SignalWeights.For(kind),
        Detail = detail,
    };
}
