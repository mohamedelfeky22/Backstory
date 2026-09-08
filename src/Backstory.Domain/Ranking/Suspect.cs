using System.Text.Json.Serialization;

namespace Backstory.Domain;

/// <summary>A resolved frame with its score and its reasons.</summary>
public sealed record Suspect
{
    [JsonPropertyName("frame_ordinal")]
    public required int FrameOrdinal { get; init; }

    [JsonPropertyName("path")]
    public required string Path { get; init; }

    [JsonPropertyName("line")]
    public required int Line { get; init; }

    [JsonPropertyName("symbol")]
    public required string Symbol { get; init; }

    [JsonPropertyName("signals")]
    public required IReadOnlyList<Signal> Signals { get; init; }

    [JsonPropertyName("score")]
    public required int Score { get; init; }

    [JsonPropertyName("rank")]
    public required int Rank { get; init; }

    /// <summary>
    /// The invariant that carries Principle VII: the score equals the sum of the
    /// signals that produced it, exactly.
    /// </summary>
    /// <remarks>
    /// A score exceeding its stated reasons is a confidence value in disguise, which
    /// FR-013 forbids and which the entire ranking design exists to avoid. Enforcing
    /// it here means no code path can produce one.
    /// </remarks>
    public string? Validate()
    {
        var sum = 0;
        foreach (var signal in Signals)
        {
            if (signal.Weight != SignalWeights.For(signal.Kind))
            {
                return $"suspect {FrameOrdinal}: signal {signal.Kind} carries weight {signal.Weight}, expected {SignalWeights.For(signal.Kind)}";
            }

            sum += signal.Weight;
        }

        return sum == Score
            ? null
            : $"suspect {FrameOrdinal}: score {Score} does not equal the sum of its signals ({sum})";
    }
}
