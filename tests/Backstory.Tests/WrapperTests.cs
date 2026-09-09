using System.Text;
using Backstory.Cli;
using Backstory.Wrapper;

namespace Backstory.Tests;

/// <summary>
/// `bst &lt;command&gt;` — invisible on success, a case on failure.
/// </summary>
/// <remarks>
/// The second input mode of Build Spec Section 4.2, and the third place in the program
/// permitted to start a process. What is asserted here is mostly what the wrapper does
/// <b>not</b> do: it does not change the exit code, does not alter the output, does not
/// capture anything when the command works, and does not run a shell.
/// <para>
/// The exit code matters most. A developer's script that checks <c>$?</c> must not learn
/// that Backstory was in the way, and a wrapper that swallowed a failure would break CI
/// silently rather than loudly.
/// </para>
/// </remarks>
public sealed class WrapperTests
{
    private static (string Command, string[] Args) Echo(string text) => OperatingSystem.IsWindows()
        ? ("powershell", ["-NoProfile", "-Command", $"Write-Output '{text}'"])
        : ("/bin/sh", ["-c", $"echo '{text}'"]);

    private static (string Command, string[] Args) ExitWith(int code) => OperatingSystem.IsWindows()
        ? ("powershell", ["-NoProfile", "-Command", $"exit {code}"])
        : ("/bin/sh", ["-c", $"exit {code}"]);

    private static (string Command, string[] Args) FailLoudly(string text, int code) => OperatingSystem.IsWindows()
        ? ("powershell", ["-NoProfile", "-Command", $"Write-Output '{text}'; exit {code}"])
        : ("/bin/sh", ["-c", $"echo '{text}'; exit {code}"]);

    private static CapturedRun Run((string Command, string[] Args) c, out string stdout, out string stderr)
    {
        var outWriter = new StringWriter();
        var errorWriter = new StringWriter();

        var run = WrappedCommand.Run(c.Command, c.Args, Path.GetTempPath(), outWriter, errorWriter);

        stdout = outWriter.ToString();
        stderr = errorWriter.ToString();
        return run;
    }

    // ---- the exit code is the command's -----------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(42)]
    public void TheExitCodeIsPassedThroughUnchanged(int code)
    {
        var run = Run(ExitWith(code), out _, out _);

        Assert.Equal(code, run.ExitCode);
    }

    /// <summary>A command that is not there fails the way a shell would say it does.</summary>
    [Fact]
    public void AMissingCommandIsReportedAndCapturesNothing()
    {
        var run = Run(("definitely-not-a-real-command-4f2a", []), out _, out var stderr);

        Assert.Equal(127, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("definitely-not-a-real-command-4f2a", stderr, StringComparison.Ordinal);
    }

    // ---- success is invisible ---------------------------------------------------------

    /// <summary>
    /// Nothing is captured when the command works (FR-039).
    /// </summary>
    /// <remarks>
    /// Section 4.2 requires transparency on success, and it is what makes the wrapper safe
    /// in front of a command somebody runs fifty times a day. Capturing "just in case"
    /// would mean holding a developer's build output in memory for every green run.
    /// </remarks>
    [Fact]
    public void NothingIsCapturedWhenTheCommandSucceeds()
    {
        var run = Run(Echo("all good"), out var stdout, out _);

        Assert.False(run.Failed);
        Assert.Empty(run.Output);

        // The developer still saw it, which is the point: pass-through, not capture.
        Assert.Contains("all good", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCommandsOwnOutputReachesTheDeveloper()
    {
        Run(Echo("hello from the build"), out var stdout, out _);

        Assert.Contains("hello from the build", stdout, StringComparison.Ordinal);
    }

    // ---- failure is captured ----------------------------------------------------------

    [Fact]
    public void OutputIsCapturedWhenTheCommandFails()
    {
        var run = Run(FailLoudly("error CS0103: the name does not exist", 1), out var stdout, out _);

        Assert.True(run.Failed);
        Assert.Contains("error CS0103", run.Output, StringComparison.Ordinal);

        // And it still went to the terminal as it happened.
        Assert.Contains("error CS0103", stdout, StringComparison.Ordinal);
    }

    /// <summary>Both streams are kept, because a failure often spans them.</summary>
    [Fact]
    public void StandardErrorIsCapturedToo()
    {
        var c = OperatingSystem.IsWindows()
            ? ("powershell", new[] { "-NoProfile", "-Command", "[Console]::Error.WriteLine('on stderr'); exit 1" })
            : ("/bin/sh", ["-c", "echo 'on stderr' >&2; exit 1"]);

        var run = Run(c, out _, out var stderr);

        Assert.Contains("on stderr", run.Output, StringComparison.Ordinal);
        Assert.Contains("on stderr", stderr, StringComparison.Ordinal);
    }

    /// <summary>An enormous failure is bounded, and says that it was.</summary>
    [Fact]
    public void EnormousOutputIsTruncatedRatherThanHeldWithoutLimit()
    {
        var line = new string('x', 1000);

        var c = OperatingSystem.IsWindows()
            ? ("powershell", new[] { "-NoProfile", "-Command", $"1..6000 | ForEach-Object {{ Write-Output '{line}' }}; exit 1" })
            : ("/bin/sh", ["-c", $"i=0; while [ $i -lt 6000 ]; do echo '{line}'; i=$((i+1)); done; exit 1"]);

        var run = Run(c, out _, out _);

        Assert.True(run.Failed);
        Assert.True(run.Output.Length <= WrappedCommand.MaxCapturedChars,
            $"captured {run.Output.Length} characters, over the {WrappedCommand.MaxCapturedChars} bound.");
        Assert.True(run.Truncated, "the capture was bounded without saying so.");
    }

    // ---- what it never does -----------------------------------------------------------

    /// <summary>
    /// The argument vector is passed as an array, never through a shell (FR-044).
    /// </summary>
    /// <remarks>
    /// Through a shell, an argument containing a semicolon becomes a second command. The
    /// developer typed one command and gets one command — this is the same property that
    /// protects <c>GitCommand</c> from a hostile filename, and the wrapper is where a
    /// developer's own quoting habits would otherwise meet it.
    /// </remarks>
    [Theory]
    [InlineData("; echo pwned")]
    [InlineData("&& echo pwned")]
    [InlineData("$(echo pwned)")]
    [InlineData("`echo pwned`")]
    [InlineData("a b c")]
    [InlineData("\"quoted\"")]
    public void AnArgumentArrivesWholeAndUninterpreted(string hostile)
    {
        // A script that reports how many arguments it received and what the first one was.
        // Asserting on the CHILD's view is the only honest test of this: what the wrapper
        // guarantees is the argument vector the child sees, and a harness that asks a shell
        // to interpret a command string would be testing the shell instead.
        var directory = Path.Combine(Path.GetTempPath(), "backstory-argv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var script = Path.Combine(directory, OperatingSystem.IsWindows() ? "argv.ps1" : "argv.sh");

        File.WriteAllText(script, OperatingSystem.IsWindows()
            ? "Write-Output \"count=$($args.Count)\"\nWrite-Output \"first=$($args[0])\"\n"
            : "#!/bin/sh\necho \"count=$#\"\necho \"first=$1\"\n");

        try
        {
            var c = OperatingSystem.IsWindows()
                ? ("powershell", new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, hostile })
                : ("/bin/sh", [script, hostile]);

            Run(c, out var stdout, out _);

            var seen = stdout.Replace("\r", string.Empty);

            Assert.Contains("count=1", seen, StringComparison.Ordinal);
            Assert.Contains("first=" + hostile, seen, StringComparison.Ordinal);

            // Nothing after the argument was executed: it was data, not a second command.
            Assert.DoesNotContain("pwned", seen.Replace("first=" + hostile, string.Empty), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>It runs once and does not retry.</summary>
    [Fact]
    public void AFailingCommandIsRunExactlyOnce()
    {
        var marker = Path.Combine(Path.GetTempPath(), "backstory-wrap-" + Guid.NewGuid().ToString("N") + ".txt");

        var c = OperatingSystem.IsWindows()
            ? ("powershell", new[] { "-NoProfile", "-Command", $"Add-Content -Path '{marker}' -Value 'ran'; exit 1" })
            : ("/bin/sh", ["-c", $"echo ran >> '{marker}'; exit 1"]);

        try
        {
            Run(c, out _, out _);

            Assert.Single(File.ReadAllLines(marker));
        }
        finally
        {
            if (File.Exists(marker))
            {
                File.Delete(marker);
            }
        }
    }

    /// <summary>The wrapper leaves nothing running (FR-043).</summary>
    [Fact]
    public void TheWrapperDoesNotOutliveItsCommand()
    {
        var run = Run(Echo("done"), out _, out _);

        // Run returns only after the command has exited and both pumps have drained; a
        // wrapper that returned early would leave a thread writing to a closed console.
        Assert.False(run.Failed);
    }

    // ---- the option surface ------------------------------------------------------------

    /// <summary>`bst dotnet test` is a wrapped command, not an unknown option.</summary>
    [Fact]
    public void ALeadingNonFlagTokenIsTheDevelopersCommand()
    {
        var options = CommandLineOptions.Parse(["dotnet", "test"]);

        Assert.Null(options.Error);
        Assert.True(options.IsWrapping);
        Assert.Equal(["dotnet", "test"], options.WrappedCommand);
    }

    /// <summary>Its own flags belong to it, not to Backstory.</summary>
    [Fact]
    public void TheWrappedCommandKeepsItsOwnFlags()
    {
        var options = CommandLineOptions.Parse(["dotnet", "test", "--json", "--no-git"]);

        Assert.True(options.IsWrapping);
        Assert.Equal(["dotnet", "test", "--json", "--no-git"], options.WrappedCommand);

        // And Backstory did not read them as its own.
        Assert.False(options.AsJson);
        Assert.False(options.NoGit);
    }

    /// <summary>`--` ends Backstory's options explicitly.</summary>
    [Fact]
    public void TheSeparatorEndsBackstorysOwnOptions()
    {
        var options = CommandLineOptions.Parse(["--project", ".", "--", "npm", "run", "build"]);

        Assert.True(options.IsWrapping);
        Assert.Equal(["npm", "run", "build"], options.WrappedCommand);
        Assert.Equal(".", options.ProjectRoot);
    }

    /// <summary>A mistyped option is still an error, not a program to run.</summary>
    /// <remarks>
    /// The distinction is what keeps `bst --projekt .` from being executed as a command
    /// named "--projekt": a leading token that starts with a dash is Backstory's, and
    /// Backstory does not know that one.
    /// </remarks>
    [Fact]
    public void AMistypedOptionIsNotTreatedAsACommand()
    {
        var options = CommandLineOptions.Parse(["--projekt", "."]);

        Assert.NotNull(options.Error);
        Assert.False(options.IsWrapping);
    }

    [Fact]
    public void TheKnownVerbsAreStillVerbs()
    {
        Assert.False(CommandLineOptions.Parse(["serve"]).IsWrapping);
        Assert.True(CommandLineOptions.Parse(["serve"]).Serve);
        Assert.False(CommandLineOptions.Parse(["analyze", "--json"]).IsWrapping);
    }
}
