using Backstory.Domain;

namespace Backstory.Ranking;

/// <summary>Scores and orders the resolved frames.</summary>
/// <remarks>
/// Arithmetic over named signals, and deliberately nothing cleverer. The score is the
/// sum of the signals that fired, which means a developer reading "score 150" can
/// find exactly two sentences beneath it that add up. Section 5.1 chose that over a
/// model-generated confidence precisely because it is falsifiable: a number you
/// cannot argue with is a number you can only obey.
/// <para>
/// The scores are not normalised into a percentage. "73% confident" reads as a
/// judgement the system has not made.
/// </para>
/// </remarks>
public static class SuspectRanker
{
    /// <summary>Ranks every resolved frame.</summary>
    public static IReadOnlyList<Suspect> Rank(
        IReadOnlyList<Frame> frames,
        IReadOnlyList<GitEvidence> evidence,
        RankingContext context)
    {
        var byPath = new Dictionary<string, GitEvidence>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in evidence)
        {
            byPath[item.Path] = item;
        }

        var scored = new List<Suspect>();

        foreach (var frame in frames)
        {
            if (!frame.Resolved)
            {
                // Unresolved frames are accounted for elsewhere, with a reason. They
                // are not suspects: there is no file to suspect.
                continue;
            }

            byPath.TryGetValue(frame.ResolvedPath!, out var forFrame);
            var signals = SignalEvaluator.Evaluate(frame, forFrame, context);

            var score = 0;
            foreach (var signal in signals)
            {
                score += signal.Weight;
            }

            scored.Add(new Suspect
            {
                FrameOrdinal = frame.Ordinal,
                Path = frame.ResolvedPath!,
                Line = frame.Line ?? 0,
                Symbol = frame.Symbol,
                Signals = signals,
                Score = score,
                Rank = 0,
            });
        }

        // Highest score first; ties broken by frame ordinal, so with no evidence to
        // separate two suspects the one nearer the throw site wins. Stable across runs
        // because both keys are deterministic (FR-035).
        scored.Sort((a, b) => b.Score != a.Score
            ? b.Score.CompareTo(a.Score)
            : a.FrameOrdinal.CompareTo(b.FrameOrdinal));

        var ranked = new List<Suspect>(scored.Count);
        for (var i = 0; i < scored.Count; i++)
        {
            ranked.Add(scored[i] with { Rank = i + 1 });
        }

        return ranked;
    }
}
