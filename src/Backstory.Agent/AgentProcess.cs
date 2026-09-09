using System.Diagnostics;
using Backstory.Domain;

namespace Backstory.Agent;

/// <summary>Runs the developer's agent as a child process, and can always stop it.</summary>
/// <remarks>
/// The second place in the codebase that starts a process, and the first that runs
/// something Backstory did not choose. <c>GitCommand</c> is the model, but the confinement
/// has a different shape and the difference is worth stating rather than discovering:
/// <list type="bullet">
/// <item><b>No allowlist is possible.</b> The whole point is that the developer names a
/// command Backstory has never heard of. What confines this instead is that the profile
/// was configured in advance, deliberately, and is run <b>exactly</b> as configured —
/// no argument added, reordered or inferred.</item>
/// <item><b>No shell, ever.</b> Arguments go through <see cref="ProcessStartInfo.ArgumentList"/>
/// as an array. The brief carries text a stranger may have written, and through a shell a
/// semicolon in it would become a second command.</item>
/// <item><b>No timeout.</b> A Git query that takes five seconds is broken; an agent that
/// takes five minutes is working. This one is bounded by the developer instead, which is
/// why <see cref="Stop"/> must always work.</item>
/// </list>
/// <para>
/// <b>Backstory writes no source.</b> Every change in the project after a run is the
/// agent's own, made under the agent's approval flow. This class starts a program and
/// reads what it prints; it does not compose a patch or apply one.
/// </para>
/// </remarks>
public sealed class AgentProcess : IDisposable
{
    private readonly Process _process;
    private readonly ProcessGroup _group;
    private readonly OutputBuffer _output;
    private int _disposed;
    private int? _exitCode;

    private AgentProcess(Process process, ProcessGroup group, OutputBuffer output)
    {
        _process = process;
        _group = group;
        _output = output;
    }

    /// <summary>Everything the agent has written so far, bounded and offset-addressable.</summary>
    public OutputBuffer Output => _output;

    /// <summary>
    /// Whether the agent is finished. Safe to ask at any time, including after disposal.
    /// </summary>
    /// <remarks>
    /// A disposed <see cref="Process"/> throws from <c>HasExited</c>, and this object is
    /// disposed on the path that matters most: the host shutting down while a poll is in
    /// flight. Answering "yes, it is finished" is both true — disposal kills it — and the
    /// only useful thing to say.
    /// </remarks>
    public bool HasExited
    {
        get
        {
            if (Volatile.Read(ref _disposed) == 1)
            {
                return true;
            }

            try
            {
                return _process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    /// <summary>Null until it exits on its own; null forever if it was killed.</summary>
    /// <remarks>
    /// Cached the moment it becomes available, because the underlying handle stops
    /// answering once the process object is disposed — and the run record is written from
    /// this after the fact.
    /// </remarks>
    public int? ExitCode
    {
        get
        {
            if (_exitCode is { } known)
            {
                return known;
            }

            try
            {
                if (Volatile.Read(ref _disposed) == 0 && _process.HasExited)
                {
                    _exitCode = _process.ExitCode;
                }
            }
            catch (InvalidOperationException)
            {
                // Killed, or already gone. There is no exit code to report, and inventing
                // one would make the store say something specific and wrong.
            }

            return _exitCode;
        }
    }

    /// <summary>Whether the process tree is held by a real job object, or only by the fallback.</summary>
    public bool KillIsGuaranteed => _group.IsGuaranteed;

    /// <summary>Starts the agent, or explains why it could not start.</summary>
    /// <returns>Null when the command could not be started — the run is <c>failed_to_start</c>.</returns>
    public static AgentProcess? Start(AgentInvocation invocation, out string? failure)
    {
        var info = new ProcessStartInfo
        {
            FileName = invocation.Command,
            WorkingDirectory = invocation.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = invocation.StandardInput is not null,

            // Never a shell. This single line is most of what separates "run the
            // configured agent" from "run whatever this text says".
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in invocation.Args)
        {
            info.ArgumentList.Add(arg);
        }

        // Where the brief is, for an agent that would rather open a file than read stdin —
        // and for one whose own wrapper script wants it. The PATH, never the brief: an
        // environment variable is inherited by everything the agent starts, and the brief
        // is the densest document of the developer's private context this product makes.
        //
        // Not set at all when no file was written, rather than set to an empty string that
        // an agent would dutifully try to open.
        if (invocation.BriefPath.Length > 0)
        {
            info.Environment["BACKSTORY_BRIEF"] = invocation.BriefPath;
        }

        var group = ProcessGroup.Create();
        var process = new Process { StartInfo = info };

        try
        {
            if (!process.Start())
            {
                failure = $"{invocation.Command} could not be started.";
                group.Dispose();
                process.Dispose();
                return null;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // The commonest real case: the agent was uninstalled since it was configured.
            // A sentence the developer can act on, never a raw exception message, and
            // never a path outside the project.
            failure = $"{invocation.Command} could not be started. Check it is installed and on your PATH.";
            group.Dispose();
            process.Dispose();
            return null;
        }

        group.Add(process);

        var output = new OutputBuffer();
        var agent = new AgentProcess(process, group, output);

        // Character-wise rather than line-wise: agents print spinners and progress with
        // no trailing newline, and a line reader would leave the panel blank for exactly
        // as long as the developer was watching it work.
        Pump(process.StandardOutput, output);
        Pump(process.StandardError, output);

        if (invocation.StandardInput is not null)
        {
            WriteBriefToStandardInput(process, invocation.StandardInput);
        }

        failure = null;
        return agent;
    }

    /// <summary>Kills the agent and everything it started.</summary>
    /// <remarks>
    /// No graceful window, and that is deliberate. The engineering instinct is a polite
    /// request followed by force; it trades a bound the release gate measures (AC-10: one
    /// second, tree included) for a courtesy to a process that is being stopped because
    /// it is doing the wrong thing. The developer pressing Stop has already said what
    /// they want.
    /// <para>
    /// Edits the agent had already made stay on disk. Backstory cannot undo them without
    /// writing to source, which Principle VI forbids — so the interface says the work is
    /// incomplete rather than pretending nothing happened.
    /// </para>
    /// </remarks>
    public void Stop()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit();
            }

            // Read while the handle still answers. After disposal it does not, and the
            // run record is written from this.
            _exitCode ??= _process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone, or gone between the check and the kill. Either way the
            // post-condition holds.
        }
    }

    /// <summary>Waits for the agent to finish on its own.</summary>
    public void WaitForExit() => _process.WaitForExit();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Stop();

        // Closing the job's last handle is what kills a tree Backstory is no longer
        // around to walk. FR-020 and SC-004 are this line.
        _group.Dispose();
        _process.Dispose();
    }

    private static void Pump(StreamReader reader, OutputBuffer output)
    {
        var thread = new Thread(() =>
        {
            var buffer = new char[4096];

            // One filter per stream, kept across reads: a control sequence can straddle a
            // chunk boundary, and a per-chunk strip would leak its tail onto the screen.
            var filter = new ControlSequenceFilter();

            try
            {
                int read;
                while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    // Cleaned before it is stored, so nothing downstream — the panel, the
                    // raw toggle, the explanation, the run record — has ever seen an escape
                    // byte. Interpreting them in a browser is the vulnerability class this
                    // avoids rather than guards against.
                    output.Append(filter.Filter(buffer.AsSpan(0, read)));
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // The pipe closed because the process ended, which is the normal way for
                // this loop to finish.
            }
        })
        {
            IsBackground = true,
            Name = "backstory-agent-output",
        };

        thread.Start();
    }

    private static void WriteBriefToStandardInput(Process process, string brief)
    {
        try
        {
            process.StandardInput.Write(brief);
            process.StandardInput.Flush();
            process.StandardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // An agent that exited before reading its input. The run will end on its own
            // and be recorded with whatever it managed to say.
        }
    }
}
