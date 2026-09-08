using System.Globalization;

namespace Backstory.Domain;

/// <summary>Turns an elapsed span into the phrase a developer would use.</summary>
/// <remarks>
/// "6 minutes ago" is the phrase Build Spec 3.3 puts at the centre of the product
/// demo, so it is worth getting right in one place rather than two.
/// <para>
/// Pure, and it takes the elapsed span rather than reading a clock: Principle I makes
/// the instant an input, and a formatting helper that quietly consulted the system
/// clock would put a clock read back into the analysis path through the back door.
/// </para>
/// </remarks>
public static class RelativeTime
{
    /// <summary>Describes how long ago <paramref name="then"/> was, relative to <paramref name="now"/>.</summary>
    public static string Describe(DateTimeOffset then, DateTimeOffset now) => Describe(now - then);

    /// <summary>Describes an elapsed span.</summary>
    public static string Describe(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            // A commit dated in the future: clock skew between machines, or a rebase
            // that rewrote dates. Neither is worth a confusing negative phrase.
            return "just now";
        }

        return elapsed switch
        {
            { TotalMinutes: < 1 } => "moments ago",
            { TotalMinutes: < 60 } => Plural((int)elapsed.TotalMinutes, "minute"),
            { TotalHours: < 24 } => Plural((int)elapsed.TotalHours, "hour"),
            { TotalDays: < 31 } => Plural((int)elapsed.TotalDays, "day"),
            { TotalDays: < 365 } => Plural((int)(elapsed.TotalDays / 30), "month"),
            _ => "over a year ago",
        };
    }

    private static string Plural(int amount, string unit) =>
        amount == 1
            ? string.Create(CultureInfo.InvariantCulture, $"1 {unit} ago")
            : string.Create(CultureInfo.InvariantCulture, $"{amount} {unit}s ago");
}
