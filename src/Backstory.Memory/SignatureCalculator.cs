using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Backstory.Domain;

namespace Backstory.Memory;

/// <summary>Decides when two errors are "the same error".</summary>
/// <remarks>
/// Build Spec Section 9 asks for something deliberately simple with no clustering: a
/// hash of the error type and message with the variable parts stripped, so that
/// "Order 4417 not found" and "Order 9982 not found" match while a
/// NullReferenceException and an InvalidOperationException do not.
/// <para>
/// <b>The failure modes are asymmetric, and that shapes every choice here.</b>
/// Over-normalising merges genuinely different errors and shows a developer a "prior
/// resolution" that has nothing to do with their problem — worse than useless,
/// because it misleads at the moment they are least able to check. Under-normalising
/// merely fails to recognise a repeat, which costs an opportunity and misleads nobody.
/// So only patterns that are unambiguously variable data are normalised, and anything
/// doubtful is left alone.
/// </para>
/// </remarks>
public static partial class SignatureCalculator
{
    // Order matters: the most specific shapes are replaced first, so a GUID is not
    // first chewed into fragments by the digit rule.

    [GeneratedRegex(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b")]
    private static partial Regex Guid();

    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:?\d{2})?")]
    private static partial Regex Timestamp();

    [GeneratedRegex(@"(?:[A-Za-z]:[\\/]|/)[^\s'""]{2,}")]
    private static partial Regex AbsolutePath();

    [GeneratedRegex(@"\b0x[0-9a-fA-F]+\b")]
    private static partial Regex HexNumber();

    [GeneratedRegex(@"'[^']*'|""[^""]*""")]
    private static partial Regex QuotedLiteral();

    [GeneratedRegex(@"\d+(?:\.\d+)?(?:ms|s|m|h)\b")]
    private static partial Regex Duration();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>Computes a signature for an error.</summary>
    /// <remarks>
    /// The error type is kept verbatim: it is the strongest evidence of what kind of
    /// failure this is, and it never carries variable data.
    /// </remarks>
    public static ErrorSignature Compute(CapturedError? error, CaptureKind kind)
    {
        var type = error?.Type ?? string.Empty;
        var message = error?.Message ?? string.Empty;

        var normalised = Normalise(message);

        // With no error at all, the kind is the only stable thing there is. Two
        // unparseable blobs of generic output are not the same error, and this keeps
        // them from colliding.
        var subject = type.Length == 0 && normalised.Length == 0
            ? $"kind:{kind}"
            : $"{type}|{normalised}";

        return new ErrorSignature
        {
            Value = Hash(subject),
            Normalised = subject,
        };
    }

    /// <summary>Replaces the variable parts of a message with fixed tokens.</summary>
    internal static string Normalise(string message)
    {
        if (message.Length == 0)
        {
            return string.Empty;
        }

        var text = message;

        text = Guid().Replace(text, "<guid>");
        text = Timestamp().Replace(text, "<timestamp>");
        text = AbsolutePath().Replace(text, "<path>");
        text = HexNumber().Replace(text, "<hex>");
        text = QuotedLiteral().Replace(text, "<literal>");
        text = Duration().Replace(text, "<duration>");
        text = Number().Replace(text, "<n>");

        // Collapse whitespace last: a message wrapped differently by two terminals is
        // the same message.
        return Whitespace().Replace(text, " ").Trim();
    }

    private static string Hash(string subject)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(subject));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }
}
