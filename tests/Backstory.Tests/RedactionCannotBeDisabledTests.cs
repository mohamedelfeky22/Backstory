using Backstory.Cli;
using Backstory.Resolution;

namespace Backstory.Tests;

/// <summary>
/// Principle VIII admits no exception, so no bypass is offered anywhere.
/// </summary>
/// <remarks>
/// Until now that guarantee rested on the absence of code, which nothing could
/// notice being reintroduced. These tests fail if someone adds a bypass, which is
/// the only form of the guarantee that survives contact with a future contributor.
/// </remarks>
public sealed class RedactionCannotBeDisabledTests
{
    [Theory]
    [InlineData("--no-redact")]
    [InlineData("--no-redaction")]
    [InlineData("--disable-redaction")]
    [InlineData("--plain")]
    [InlineData("--raw")]
    [InlineData("--unmask")]
    [InlineData("--show-secrets")]
    public void CommandSurfaceRejectsAnyBypassFlag(string flag)
    {
        var options = CommandLineOptions.Parse([flag]);

        Assert.NotNull(options.Error);
    }

    /// <summary>
    /// Locks the accepted flag set. A new flag is fine; a new flag whose name is
    /// about redaction is not, and this test is where that conversation happens.
    /// </summary>
    [Fact]
    public void AcceptedFlagsAreExactlyTheDocumentedSet()
    {
        // Flags that take a value, and flags that do not. Passing a value to a
        // value-less flag would make the value itself look like an unknown option.
        (string Flag, string[] Args)[] documented =
        [
            ("--project", ["--project", "."]),
            ("--input", ["--input", "x.txt"]),
            ("--context", ["--context", "5"]),
            ("--json", ["--json"]),
            ("--version", ["--version"]),
            ("analyze", ["analyze"]),
        ];

        foreach (var (flag, args) in documented)
        {
            var options = CommandLineOptions.Parse(args);
            Assert.False(
                options.Error?.StartsWith("unknown option", StringComparison.Ordinal) ?? false,
                $"{flag} should be accepted");
        }

        // Anything outside that set is rejected, so a bypass cannot be smuggled in
        // as an undocumented option.
        Assert.StartsWith("unknown option", CommandLineOptions.Parse(["--redaction=off"]).Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The type itself offers no lever: no constructor argument, no property, no
    /// mode. Masking is what Redactor does, not something it can be asked not to do.
    /// </summary>
    [Fact]
    public void RedactorHasNoOffSwitch()
    {
        const string secret = "Server=db;User Id=sa;Password=hunter2Secret;";

        var redactor = new Redactor();

        Assert.DoesNotContain("hunter2Secret", redactor.Text(secret), StringComparison.Ordinal);
        Assert.True(redactor.Report().Count > 0);
    }

    /// <summary>
    /// Environment variables are the other classic bypass route. None is consulted.
    /// </summary>
    [Theory]
    [InlineData("BACKSTORY_NO_REDACT")]
    [InlineData("BACKSTORY_REDACTION")]
    [InlineData("NO_REDACT")]
    public void EnvironmentVariablesDoNotDisableMasking(string name)
    {
        var previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, "1");

        try
        {
            var masked = new Redactor().Text("token: eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abcdefghijk");
            Assert.Contains("[redacted:", masked, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, previous);
        }
    }
}
