using System.Security.Cryptography;
using System.Text;

namespace Backstory.Ui;

/// <summary>The secret that distinguishes this interface from everything else on the machine.</summary>
/// <remarks>
/// Loopback is not a security boundary. Any page open in the developer's browser can
/// issue requests to <c>127.0.0.1</c>, and this particular port reads their source
/// code — so a page that could drive it would be reading their work. The token is what
/// a stranger cannot guess and cannot read: the same-origin policy stops another page
/// fetching the HTML that carries it.
/// <para>
/// It lives for one run and is never written down. A token in a file or a log outlives
/// the session it authorises, which turns a per-run secret into a credential lying
/// around on disk.
/// </para>
/// </remarks>
public sealed class SessionToken
{
    /// <summary>256 bits. Long enough that guessing is not a strategy.</summary>
    private const int Bytes = 32;

    private readonly byte[] _value;

    /// <summary>The token as the browser will send it back.</summary>
    public string Value { get; }

    public SessionToken()
    {
        // RandomNumberGenerator, not Random: the latter is banned repository-wide for
        // determinism, and would be the wrong choice here for a second reason.
        Value = Convert.ToHexString(RandomNumberGenerator.GetBytes(Bytes));
        _value = Encoding.ASCII.GetBytes(Value);
    }

    /// <summary>
    /// Whether a presented token is this one.
    /// </summary>
    /// <remarks>
    /// Compared in constant time. An ordinary string comparison returns as soon as two
    /// characters differ, and the time it took says how many characters were right —
    /// which is enough to recover a secret one character at a time. The length is not
    /// secret, so returning early on a length mismatch costs nothing.
    /// </remarks>
    public bool Matches(string? presented)
    {
        if (presented is null || presented.Length != Value.Length)
        {
            return false;
        }

        Span<byte> candidate = stackalloc byte[Bytes * 2];

        return Encoding.ASCII.TryGetBytes(presented, candidate, out var written)
            && written == _value.Length
            && CryptographicOperations.FixedTimeEquals(candidate[..written], _value);
    }
}
