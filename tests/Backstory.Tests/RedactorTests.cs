using Backstory.Resolution;

namespace Backstory.Tests;

/// <summary>Covers SC-009 and Principle VIII.</summary>
public sealed class RedactorTests
{
    [Theory]
    [InlineData("\"Server=db;User Id=sa;Password=hunter2Secret;\"", "connection_string")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dBjftJeZ4CVPmB92K27uhbUJU1p1r", "jwt")]
    [InlineData("AKIAIOSFODNN7EXAMPLE", "cloud_key")]
    [InlineData("Authorization: Bearer abcdef1234567890xyz", "bearer_token")]
    [InlineData("postgres://admin:s3cret@db.internal:5432/app", "url_credentials")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIabc\n-----END RSA PRIVATE KEY-----", "private_key")]
    [InlineData("apiKey = \"sk-abcdefghijklmnopqrstuvwx\"", "api_key")]

    // The Week 2 quickstart found this one in a brief, unmasked. Underscore is a word
    // character, so \b saw no boundary between AWS_ and SECRET — and the value class
    // had no '/', which is half of what base64 is made of. Both halves of that miss
    // are asserted here, along with the other shapes the same names arrive in.
    [InlineData("AWS_SECRET_ACCESS_KEY=wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "api_key")]
    [InlineData("AZURE_CLIENT_SECRET: 8Q~kL2mNp0rStUvWxYz1234567890abcdEfGh", "api_key")]
    [InlineData("GITHUB_ACCESS_TOKEN = abcdefghijklmnopqrstuvwxyz012345", "api_key")]
    [InlineData("refresh_token=1//0gL9xYzAbCdEfGhIjKlMnOpQrStUvWxYz", "api_key")]
    [InlineData("api_key: dGhpcyBpcyBhIHNlY3JldCB2YWx1ZQ==", "api_key")]
    public void MasksSecretsVisibly(string input, string expectedKind)
    {
        var redactor = new Redactor();

        var masked = redactor.Text(input);
        var report = redactor.Report();

        // Visible, not silent: Principle VII requires the developer to see that
        // something was withheld.
        Assert.Contains("[redacted:", masked, StringComparison.Ordinal);
        Assert.True(report.Count > 0, "mask applied but not counted");
        Assert.True(report.ByKind.ContainsKey(expectedKind), $"expected kind {expectedKind}, got {string.Join(",", report.ByKind.Keys)}");
    }

    /// <summary>
    /// The other failure mode. A redactor that masks ordinary source is worse than
    /// useless - it hides the answer the developer came for.
    /// </summary>
    [Fact]
    public void LeavesOrdinaryCodeAlone()
    {
        const string code = """
            var customer = _repo.Find(order.CustomerId);
            return customer.Address.PostCode;
            """;

        var redactor = new Redactor();

        Assert.Equal(code, redactor.Text(code));
        Assert.Equal(0, redactor.Report().Count);
    }

    /// <summary>"Nothing was withheld" is stated, not implied.</summary>
    [Fact]
    public void ReportsZeroAffirmatively()
    {
        var report = new Redactor().Report();

        Assert.Equal(0, report.Count);
        Assert.NotNull(report.ByKind);
    }
}
