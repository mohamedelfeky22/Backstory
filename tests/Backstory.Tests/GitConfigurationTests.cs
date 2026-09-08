using System.Text;
using Backstory.Domain;
using Backstory.Git;

namespace Backstory.Tests;

/// <summary>
/// Backstory's view of a repository must match the developer's own.
/// </summary>
/// <remarks>
/// <c>GitCommand</c> used to run every query with <c>GIT_CONFIG_NOSYSTEM=1</c>, so that
/// a machine-level setting could not reformat output underneath it. The reasoning was
/// sound and the effect was not: Git for Windows puts <c>core.autocrlf=true</c> in the
/// system config, and without it every working file with CRLF endings differs from its
/// LF blob on every line. Each modified file came back as a complete rewrite — which
/// made "the failing line appears in the uncommitted diff", the highest-weight signal
/// in the ranking, fire for every line of every modified file.
/// <para>
/// Nothing caught it. The Git fixture sets <c>core.autocrlf=false</c> and writes LF
/// files, which is exactly the configuration in which the bug cannot occur; it took
/// running the quickstart against a real Windows checkout. So this test builds the
/// configuration the fixture avoids, by pointing Git at a system config file of its
/// own.
/// </para>
/// <para>
/// It runs alone. <c>GIT_CONFIG_SYSTEM</c> is process-wide, and setting it underneath
/// another test's Git calls would be a genuinely confusing failure to debug.
/// </para>
/// </remarks>
[Collection(ExclusiveCollection.Name)]
public sealed class GitConfigurationTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly GitRepositoryFixture _repo = new();
    private readonly string _configPath =
        Path.Combine(Path.GetTempPath(), "backstory-gitconfig-" + Guid.NewGuid().ToString("N") + ".ini");

    private readonly string? _previousSystemConfig =
        Environment.GetEnvironmentVariable("GIT_CONFIG_SYSTEM");

    public GitConfigurationTests() =>
        Assert.True(_repo.GitAvailable, "git is not on PATH; this test is about git configuration.");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("GIT_CONFIG_SYSTEM", _previousSystemConfig);
        _repo.Dispose();

        try
        {
            File.Delete(_configPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temp file is not worth failing a test over.
        }
    }

    /// <summary>Points Git at a system config carrying one setting.</summary>
    private void GiveTheMachineASystemConfig(string section, string setting, string value)
    {
        File.WriteAllText(_configPath, $"[{section}]\n\t{setting} = {value}\n");
        Environment.SetEnvironmentVariable("GIT_CONFIG_SYSTEM", _configPath);
    }

    /// <summary>
    /// The regression: a Windows checkout, where the machine says to normalise line
    /// endings and the repository is entitled to expect that to be honoured.
    /// </summary>
    [Fact]
    public void HonoursTheMachineSettingThatMakesLineEndingsWork()
    {
        // The fixture pins this locally so its own tests are stable. Removing it is
        // what lets the machine-level setting be the one that decides, which is the
        // situation on any real developer's checkout.
        Assert.True(_repo.Git("config", "--unset", "core.autocrlf").Ok);

        GiveTheMachineASystemConfig("core", "autocrlf", "true");

        // CRLF in the working tree, LF in the blob: the normal state of a Windows
        // checkout, and a file Git should report as unmodified.
        var crlf = "namespace Sample;\r\n\r\npublic sealed class Widget\r\n{\r\n    public string Go() => null!;\r\n}\r\n";
        var path = _repo.WriteBytes("src/Widget.cs", Encoding.UTF8.GetBytes(crlf));

        _repo.Commit("initial");

        var (evidence, _) = GitEvidenceReader.Read(
            _repo.Root, [(path, 5)], new GitEvidenceOptions { Now = Now });

        var single = Assert.Single(evidence);

        Assert.Equal(GitAvailability.Available, single.Availability);

        Assert.False(
            single.WorkingChange?.HasChanges,
            "an unmodified file was reported as having uncommitted changes. The machine's "
            + "core.autocrlf is being discarded, so every CRLF file differs from its LF blob "
            + "on every line — and the highest-weight ranking signal fires on all of them.");

        Assert.False(single.WorkingChange?.TouchesFailingLine);
    }

    /// <summary>
    /// And the settings that would break parsing are still overridden, whatever the
    /// machine says.
    /// </summary>
    /// <remarks>
    /// Keeping the user's configuration is not the same as trusting all of it. Both of
    /// these rename the <c>a/</c> and <c>b/</c> sides that the diff splitter reads to
    /// tell one file's section from the next, so either would silently attribute one
    /// file's changes to another.
    /// </remarks>
    [Theory]
    [InlineData("noprefix", "true")]
    [InlineData("mnemonicPrefix", "true")]
    public void OverridesTheMachineSettingsThatWouldBreakTheDiffSplitter(string setting, string value)
    {
        GiveTheMachineASystemConfig("diff", setting, value);

        var path = _repo.Write("src/Widget.cs",
            "namespace Sample;\n\npublic sealed class Widget\n{\n    public string Go() => null!;\n}\n");

        _repo.Commit("initial");

        _repo.Write("src/Widget.cs",
            "namespace Sample;\n\npublic sealed class Widget\n{\n    public string Go() => null!.ToString();\n}\n");

        var (evidence, _) = GitEvidenceReader.Read(
            _repo.Root, [(path, 5)], new GitEvidenceOptions { Now = Now });

        var single = Assert.Single(evidence);

        Assert.True(
            single.WorkingChange?.HasChanges,
            $"diff.{setting} = {value} on the machine made the working diff unreadable.");

        Assert.True(
            single.WorkingChange?.TouchesFailingLine,
            $"diff.{setting} = {value} on the machine broke the failing-line signal.");
    }

    /// <summary>
    /// An external diff driver is refused, and refused in a way that leaves a diff.
    /// </summary>
    /// <remarks>
    /// Running one would be running a command Principle VI does not permit, and it
    /// would replace Git's output with something the parsers here have never seen.
    /// Setting <c>diff.external</c> to an empty string looks like the way to stop that
    /// and is not: Git reads it as a driver that produces nothing, and every diff comes
    /// back empty. <c>--no-ext-diff</c> is the flag that actually means it.
    /// </remarks>
    [Fact]
    public void RefusesAnExternalDiffDriverWithoutLosingTheDiff()
    {
        GiveTheMachineASystemConfig("diff", "external", "false");

        var path = _repo.Write("src/Widget.cs",
            "namespace Sample;\n\npublic sealed class Widget\n{\n    public string Go() => null!;\n}\n");

        _repo.Commit("initial");

        _repo.Write("src/Widget.cs",
            "namespace Sample;\n\npublic sealed class Widget\n{\n    public string Go() => null!.ToString();\n}\n");

        var (evidence, _) = GitEvidenceReader.Read(
            _repo.Root, [(path, 5)], new GitEvidenceOptions { Now = Now });

        var single = Assert.Single(evidence);

        Assert.True(
            single.WorkingChange?.HasChanges,
            "an external diff driver on the machine replaced or emptied the diff.");

        Assert.Contains("ToString", single.WorkingChange!.Diff, StringComparison.Ordinal);
    }
}
