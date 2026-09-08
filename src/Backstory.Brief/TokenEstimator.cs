namespace Backstory.Brief;

/// <summary>Estimates how many tokens a brief will cost an agent.</summary>
/// <remarks>
/// A real tokenizer means a model file or a large table, both of which fight
/// ahead-of-time compilation and neither of which the constitution wants inside
/// Backstory. The estimate does not need to be exact; it needs to keep a budget
/// honest and produce the same number every run.
/// <para>
/// Two cheap estimates are taken and the larger wins. Character count over four
/// approximates prose; word count times 1.3 approximates code, which tokenises far
/// denser because punctuation and identifiers split. Taking the larger errs toward
/// overestimating, which fails safe: a brief slightly under budget is harmless, one
/// slightly over is a rejected request.
/// </para>
/// <para>
/// The figure is reported as an estimate wherever it appears. A developer told
/// "1,240 tokens" will believe it; told it is an estimate, they will not be surprised
/// when their agent counts differently.
/// </para>
/// </remarks>
public static class TokenEstimator
{
    /// <summary>Build Spec 6.2's default budget.</summary>
    public const int DefaultBudget = 3_000;

    private const double CharactersPerToken = 4.0;
    private const double TokensPerWord = 1.3;

    /// <summary>Estimates the token count of <paramref name="text"/>.</summary>
    public static int Estimate(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var byCharacters = text.Length / CharactersPerToken;
        var byWords = CountWords(text) * TokensPerWord;

        return (int)Math.Ceiling(Math.Max(byCharacters, byWords));
    }

    /// <summary>
    /// Counts whitespace-separated runs. Deliberately simple: a more careful splitter
    /// would give a different wrong answer at greater cost.
    /// </summary>
    private static int CountWords(string text)
    {
        var words = 0;
        var inWord = false;

        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                inWord = false;
                continue;
            }

            if (!inWord)
            {
                words++;
                inWord = true;
            }
        }

        return words;
    }
}
