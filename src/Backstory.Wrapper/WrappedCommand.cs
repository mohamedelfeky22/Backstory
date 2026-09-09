using System.Diagnostics;
using System.Text;

namespace Backstory.Wrapper;

/// <summary>Runs the command the developer typed, and keeps what it said if it failed.</summary>
/// <remarks>
/// The third confined process exception, and the one that needs a reading of Principle VI
/// rather than a clause of it. Build Spec Section 8.3 says Backstory never executes project
/// commands "on its own", while Section 4.2 requires this wrapper outright; the reading
/// taken is that the prohibition is on Backstory executing a command <b>of its own accord</b>.
/// <para>
/// What confines it, in place of Git's allowlist:
/// </para>
/// <list type="bullet">
/// <item><b>The developer typed it.</b> The argument vector is passed through as an array,
/// exactly as given. Nothing is chosen, added, reordered, inferred or retried.</item>
/// <item><b>No shell, ever.</b> The same property that protects <c>GitCommand</c> from a
/// hostile filename.</item>
/// <item><b>One command.</b> It runs once and never runs a second.</item>
/// <item><b>It lives for that command.</b> When the command exits, this exits.</item>
/// </list>
/// <para>
/// <b>Standard input is inherited and the output streams are piped.</b> Capture requires
/// the streams — there is no way to read what a child writes to an inherited handle — so
/// the cost is that a program checking whether its output is a terminal will see that it
/// is not: colour goes, progress bars go, and a few tools change format. Content and exit
/// code are unchanged. A pseudo-terminal would close that gap at the price of a
/// platform-specific second I/O path, and is recorded in research R8 as the answer if this
/// proves unacceptable.
/// </para>
/// </remarks>
public static class WrappedCommand
{
    /// <summary>
    /// Beyond this, captured output is truncated rather than held.
    /// </summary>
    /// <remarks>
    /// A build that fails after printing 400 MB is a real thing. The analysis stage caps
    /// its input anyway; capping here keeps the wrapper's own memory bounded, and the
    /// truncation is reported rather than silent.
    /// </remarks>
    public const int MaxCapturedChars = 4 * 1024 * 1024;

    /// <summary>Runs it, streaming through to the terminal, keeping a copy if it fails.</summary>
    /// <param name="command">The program, as typed.</param>
    /// <param name="args">Its arguments, in order, exactly as typed.</param>
    /// <param name="workingDirectory">Where the developer ran it.</param>
    /// <param name="out">Where the command's own stdout goes — the developer's terminal.</param>
    /// <param name="error">Where its stderr goes.</param>
    public static CapturedRun Run(
        string command,
        IReadOnlyList<string> args,
        string workingDirectory,
        TextWriter @out,
        TextWriter error)
    {
        var info = new ProcessStartInfo
        {
            FileName = command,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,

            // Standard input is NOT redirected, so it stays the developer's: an
            // interactive command is still interactive through the wrapper (FR-042).
            RedirectStandardInput = false,

            UseShellExecute = false,
        };

        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = info };

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // The shell's own answer to a command that is not there, and the same exit
            // code a shell would give: 127. Nothing is captured, because nothing ran.
            error.WriteLine($"backstory: {command}: {ex.Message}");
            return new CapturedRun(127, string.Empty, Truncated: false);
        }

        var captured = new StringBuilder();
        var gate = new Lock();
        var truncated = false;

        // Both streams are teed into one buffer in arrival order, because that is how the
        // developer saw them and how the analysis will read them. A build error and the
        // line of context above it are frequently on different streams.
        var pumpOut = Pump(process.StandardOutput, @out, captured, gate, () => truncated = true);
        var pumpError = Pump(process.StandardError, error, captured, gate, () => truncated = true);

        process.WaitForExit();
        pumpOut.Join();
        pumpError.Join();

        @out.Flush();
        error.Flush();

        var exitCode = process.ExitCode;

        // Success is invisible: nothing captured, nothing to record, and the store is
        // never even opened by the caller.
        return exitCode == 0
            ? new CapturedRun(exitCode, string.Empty, Truncated: false)
            : new CapturedRun(exitCode, captured.ToString(), truncated);
    }

    private static Thread Pump(
        StreamReader reader,
        TextWriter destination,
        StringBuilder captured,
        Lock gate,
        Action onTruncated)
    {
        var thread = new Thread(() =>
        {
            var buffer = new char[4096];

            try
            {
                int read;
                while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    // Through to the developer first. What they see is the command's own
                    // output, at the moment it produced it (FR-041).
                    destination.Write(buffer, 0, read);
                    destination.Flush();

                    lock (gate)
                    {
                        if (captured.Length + read <= MaxCapturedChars)
                        {
                            captured.Append(buffer, 0, read);
                        }
                        else
                        {
                            onTruncated();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // The pipe closed because the command ended, which is how this loop is
                // meant to finish.
            }
        })
        {
            IsBackground = true,
            Name = "backstory-wrapper-output",
        };

        thread.Start();
        return thread;
    }
}
