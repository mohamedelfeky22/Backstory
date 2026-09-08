using System.Text.RegularExpressions;
using Backstory.Domain;

namespace Backstory.Resolution;

/// <summary>Masks secrets and keeps a running count of what it withheld.</summary>
/// <remarks>
/// One Redactor is used for a whole analysis so the report covers everything
/// displayed, wherever it came from - error messages, source windows, frame text.
/// <para>
/// There is deliberately no way to disable it. Principle VIII admits no exception,
/// so the type offers no bypass to misuse: no flag, no constructor option, no
/// property.
/// </para>
/// </remarks>
public sealed partial class Redactor
{
    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----", RegexOptions.Singleline)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\bbearer\s+[A-Za-z0-9\-._~+/]{8,}={0,2}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{4,}\.eyJ[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]+")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\b[a-zA-Z][a-zA-Z0-9+.\-]*://[^\s:/@]+:[^\s:/@]+@")]
    private static partial Regex UrlCredentials();

    [GeneratedRegex("""\b(?:password|pwd)\s*=\s*[^;\s"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionString();

    [GeneratedRegex(@"\b(?:AKIA|ASIA|AGPA|AIDA)[0-9A-Z]{12,20}\b")]
    private static partial Regex CloudKey();

    /// <summary>
    /// A credential assigned to a name that says what it is.
    /// </summary>
    /// <remarks>
    /// Three things here are the result of this pattern missing
    /// <c>AWS_SECRET_ACCESS_KEY=wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY</c> in a brief
    /// during the Week 2 quickstart — the single most valuable credential the list is
    /// meant to catch.
    /// <list type="number">
    /// <item>The optional vendor prefix. <c>\b</c> finds no boundary between
    /// <c>AWS_</c> and <c>SECRET</c>, because underscore is a word character — so every
    /// <c>VENDOR_NAMED_KEY</c> environment variable slipped past a pattern written to
    /// catch exactly those.</item>
    /// <item><c>secret_access_key</c> and its neighbours in the name list. The old list
    /// carried <c>secret_key</c> and <c>access_token</c>, neither of which is what AWS
    /// calls its secret.</item>
    /// <item><c>+</c>, <c>/</c>, <c>=</c>, <c>.</c> and <c>~</c> in the value. The old
    /// class was alphanumerics, dash and underscore, which excludes three of the
    /// characters base64 is made of — and so excludes most real secrets. Azure client
    /// secrets add the other two.</item>
    /// </list>
    /// Over-matching costs a developer a masked chip they did not need; under-matching
    /// costs them a credential. Principle VIII settles which way to err.
    /// </remarks>
    [GeneratedRegex(
        """(?<![A-Za-z0-9_])(?:[A-Za-z0-9]{1,16}[_-])?(?:api[_-]?key|apikey|secret[_-]?access[_-]?key|access[_-]?key[_-]?id|secret[_-]?key|access[_-]?token|refresh[_-]?token|auth[_-]?token|client[_-]?secret)\s*[:=]\s*["']?[A-Za-z0-9\-_+/.~]{12,}={0,2}["']?""",
        RegexOptions.IgnoreCase)]
    private static partial Regex ApiKeyAssignment();

    [GeneratedRegex(@"\b(?:sk-[A-Za-z0-9]{16,}|ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[baprs]-[A-Za-z0-9\-]{10,})")]
    private static partial Regex ApiKeyPrefix();

    /// <summary>
    /// Patterns in application order, most specific first. Ordering matters: a JWT
    /// inside an Authorization header should be reported as a bearer token, and a
    /// private key block should be consumed whole before any substring of it matches
    /// something narrower.
    /// </summary>
    private static (RedactionKind Kind, Regex Pattern)[] Patterns =>
    [
        (RedactionKind.PrivateKey, PrivateKey()),
        (RedactionKind.BearerToken, BearerToken()),
        (RedactionKind.Jwt, Jwt()),
        (RedactionKind.UrlCredentials, UrlCredentials()),
        (RedactionKind.ConnectionString, ConnectionString()),
        (RedactionKind.CloudKey, CloudKey()),
        (RedactionKind.ApiKey, ApiKeyAssignment()),
        (RedactionKind.ApiKey, ApiKeyPrefix()),
    ];

    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    /// <summary>
    /// Extra patterns the user supplied. Additive only.
    /// </summary>
    /// <remarks>
    /// FR-034 lets a developer extend redaction with their own literals and patterns -
    /// an internal hostname, a customer identifier, a token shape the built-in set does
    /// not know. It cannot subtract: there is no way to disable a built-in pattern,
    /// because Principle VIII admits no exception and a deny list that could also
    /// permit would be a bypass wearing a helpful name.
    /// </remarks>
    private readonly List<Regex> _userPatterns = [];

    /// <summary>Creates a redactor with the built-in pattern set.</summary>
    public Redactor()
    {
    }

    /// <summary>Creates a redactor that also masks the user's own literals and patterns.</summary>
    /// <param name="entries">
    /// One entry per line. A line beginning <c>re:</c> is a regular expression;
    /// anything else is matched literally. Blank lines and lines beginning <c>#</c>
    /// are ignored.
    /// </param>
    public Redactor(IEnumerable<string> entries)
    {
        foreach (var raw in entries)
        {
            var entry = raw.Trim();
            if (entry.Length == 0 || entry.StartsWith('#'))
            {
                continue;
            }

            var pattern = entry.StartsWith("re:", StringComparison.Ordinal)
                ? entry[3..]
                : Regex.Escape(entry);

            try
            {
                // Interpreted rather than compiled: RegexOptions.Compiled emits IL at
                // runtime, which ahead-of-time compilation does not allow.
                _userPatterns.Add(new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1)));
            }
            catch (ArgumentException)
            {
                // A malformed pattern is the user's typo, not a reason to abandon the
                // analysis they are waiting on. The built-in set still applies.
            }
        }
    }

    /// <summary>Masks every secret in <paramref name="text"/> and records what was masked.</summary>
    /// <remarks>
    /// Values are replaced by a visible typed marker such as "[redacted: jwt]", never
    /// removed. Principle VII requires the developer to be able to see that something
    /// was withheld - silent removal would leave them reading source that does not
    /// match what is on disk without knowing why.
    /// </remarks>
    public string Text(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        foreach (var (kind, pattern) in Patterns)
        {
            var label = WireName(kind);
            text = pattern.Replace(text, _ =>
            {
                _counts[label] = _counts.GetValueOrDefault(label) + 1;
                return $"[redacted: {label}]";
            });
        }

        foreach (var pattern in _userPatterns)
        {
            try
            {
                text = pattern.Replace(text, _ =>
                {
                    _counts["user_pattern"] = _counts.GetValueOrDefault("user_pattern") + 1;
                    return "[redacted: user_pattern]";
                });
            }
            catch (RegexMatchTimeoutException)
            {
                // A pathological user pattern must not hang an analysis. The built-in
                // masking has already been applied, so nothing is exposed by moving on.
            }
        }

        return text;
    }

    /// <summary>Masks a list of source lines.</summary>
    public IReadOnlyList<SourceLine> Lines(IReadOnlyList<SourceLine> lines)
    {
        var masked = new List<SourceLine>(lines.Count);

        foreach (var line in lines)
        {
            masked.Add(line with { Text = Text(line.Text) });
        }

        return masked;
    }

    /// <summary>Returns what was withheld.</summary>
    /// <remarks>
    /// The count is reported even when zero so "nothing was withheld" is an
    /// affirmative statement rather than an absence the reader has to infer.
    /// </remarks>
    public RedactionReport Report()
    {
        var total = 0;
        foreach (var n in _counts.Values)
        {
            total += n;
        }

        // Sorted so the document is byte-identical across runs (FR-026).
        var ordered = new SortedDictionary<string, int>(_counts, StringComparer.Ordinal);

        return new RedactionReport
        {
            Count = total,
            ByKind = ordered,
        };
    }

    /// <summary>The snake_case wire name for a redaction kind.</summary>
    private static string WireName(RedactionKind kind) => kind switch
    {
        RedactionKind.ConnectionString => "connection_string",
        RedactionKind.BearerToken => "bearer_token",
        RedactionKind.ApiKey => "api_key",
        RedactionKind.UrlCredentials => "url_credentials",
        RedactionKind.PrivateKey => "private_key",
        RedactionKind.Jwt => "jwt",
        RedactionKind.CloudKey => "cloud_key",
        _ => "unknown",
    };
}
