using System.Diagnostics;
using System.Text;

namespace Backstory.Git;

/// <summary>How a Git invocation ended.</summary>
public enum GitOutcome
{
    Succeeded,
    GitNotFound,
    Failed,
    TimedOut,
}

/// <summary>The result of one Git invocation.</summary>
public readonly record struct GitResult(GitOutcome Outcome, string Stdout, string Stderr, bool Truncated)
{
    public bool Ok => Outcome == GitOutcome.Succeeded;
}

/// <summary>
/// Runs read-only Git queries. The only place in Backstory that starts a process.
/// </summary>
/// <remarks>
/// Principle VI permits read-only Git queries and nothing else, and the distance
/// between "we only call read-only commands" and "we cannot call anything else" is
/// the distance between a convention and a guarantee. This class is the guarantee.
/// <para>
/// Four properties matter, and each defends against a different way a read could stop
/// being a read:
/// </para>
/// <list type="number">
/// <item><b>An allowlist, not a denylist.</b> Four subcommands are permitted and
/// everything else is refused. A future contributor reaching for <c>git stash</c> to
/// unstick something has to defeat an explicit check rather than simply not think
/// about it.</item>
/// <item><b>No shell, ever.</b> Arguments are passed as an array. Through a shell,
/// a filename containing a semicolon becomes a second command - and captured text is
/// exactly where a hostile filename would come from.</item>
/// <item><b>Hooks disabled.</b> A repository can carry hooks that fire on read
/// commands, so "we only run read commands" would not otherwise mean "we run no code
/// a colleague committed".</item>
/// <item><b>GIT_OPTIONAL_LOCKS=0.</b> The subtlest of the four. Git will take the
/// index lock to refresh it opportunistically during ordinary reads, which is a write
/// to the repository we promised not to touch. This one environment variable is what
/// makes SC-010 true, and its absence would fail that criterion for a reason nobody
/// would guess from reading the code.</item>
/// </list>
/// </remarks>
public static class GitCommand
{
    /// <summary>
    /// The only subcommands Backstory may invoke. Adding to this list is a
    /// constitutional question, not a refactor.
    /// </summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        "rev-parse",
        "blame",
        "log",
        "diff",

        // Week 4. `status --porcelain` answers what `diff` structurally cannot: a file
        // the agent CREATED has nothing to diff against, so an untracked path is
        // invisible to every other query on this list — and FR-025 says every changed
        // file appears in the solution. Read-only, and Principle VI permits read-only
        // Git queries without naming a number.
        //
        // Added deliberately rather than quietly: CLAUDE.md and feature 002's CLI
        // contract both said "four", and both were edited in the same change. The
        // narrower alternative, `ls-files --others`, is a sixth subcommand doing less.
        "status",
    };

    /// <summary>
    /// The handful of config settings whose values the parsers here depend on.
    /// </summary>
    /// <remarks>
    /// Pinned individually rather than by discarding the user's configuration
    /// wholesale. This started as <c>GIT_CONFIG_NOSYSTEM=1</c>, on the reasoning that a
    /// machine-level setting should not reformat output underneath us — which is true,
    /// and which threw away the setting that makes Git work on Windows at all.
    /// <para>
    /// Git for Windows puts <c>core.autocrlf=true</c> in the <b>system</b> config.
    /// Without it, every working file with CRLF endings differs from its LF blob on
    /// every line, so <c>git diff</c> reports each modified file as a complete
    /// rewrite. That is not a cosmetic problem: it makes "the failing line appears in
    /// the uncommitted diff" — the highest-weight signal in the ranking — fire for
    /// every line of every modified file, and it puts whole files into a brief with a
    /// token budget. The quickstart caught it; no test did, because the test fixture
    /// sets <c>core.autocrlf=false</c> and writes LF, which is precisely the
    /// configuration the bug cannot occur in.
    /// </para>
    /// <para>
    /// So the user's configuration is kept — it is also what makes Backstory's view
    /// agree with what the developer sees in their own terminal — and only the
    /// settings that would break parsing or vary the format are overridden. The two
    /// prefix settings are not hypothetical: either one renames the <c>a/</c> and
    /// <c>b/</c> sides that <see cref="WorkingDiffIndex"/> splits a combined diff on.
    /// </para>
    /// <para>
    /// An external diff driver is neutralised with <c>--no-ext-diff</c> at the call
    /// site rather than from here. Setting <c>diff.external</c> to an empty string
    /// does not disable it — Git reads that as a driver that produces nothing, and the
    /// diff comes back empty, which is how this list first shipped and how it was
    /// caught.
    /// </para>
    /// </remarks>
    private static readonly string[] PinnedSettings =
    [
        // Both rename or remove the a/ b/ prefixes the diff splitter reads.
        "diff.noprefix=false",
        "diff.mnemonicPrefix=false",

        // Paths as recorded, not relative to a working directory or escaped.
        "diff.relative=false",
        "core.quotePath=false",
    ];

    /// <summary>Per-invocation wall-clock budget.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Per-invocation stdout cap. A generated file's diff can be megabytes.</summary>
    public const int MaxOutputBytes = 1024 * 1024;

    /// <summary>Runs a Git query in <paramref name="workingDirectory"/>.</summary>
    /// <exception cref="ArgumentException">The subcommand is not on the allowlist.</exception>
    public static GitResult Run(string workingDirectory, IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 || !Allowed.Contains(arguments[0]))
        {
            var attempted = arguments.Count == 0 ? "(none)" : arguments[0];
            throw new ArgumentException(
                $"git subcommand '{attempted}' is not permitted. Backstory may only run read-only "
                + $"queries ({string.Join(", ", Allowed.Order(StringComparer.Ordinal))}). "
                + "Principle VI permits reading the repository and nothing else.",
                nameof(arguments));
        }

        var start = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,     // never a shell; arguments stay arguments
            CreateNoWindow = true,
        };

        // Global flags first: no pager, and hooks disabled for every invocation.
        start.ArgumentList.Add("--no-pager");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("core.hooksPath=" + NullDevice);

        foreach (var setting in PinnedSettings)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(setting);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        ApplyDeterministicEnvironment(start);

        try
        {
            return Execute(start);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            return new GitResult(GitOutcome.GitNotFound, string.Empty, ex.Message, false);
        }
    }

    /// <summary>A path that exists and contains no hooks, on either platform.</summary>
    private static string NullDevice =>
        OperatingSystem.IsWindows() ? "NUL" : "/dev/null";

    /// <summary>
    /// Fixes everything about the environment that would otherwise make Git's output
    /// depend on the machine it ran on.
    /// </summary>
    /// <remarks>
    /// Three of these are correctness rather than tidiness. GIT_OPTIONAL_LOCKS stops
    /// the index refresh described above. LC_ALL and TZ remove the locale and timezone
    /// that would make output differ between machines and break SC-013.
    /// GIT_TERMINAL_PROMPT stops Git stopping to ask for credentials, which would turn
    /// a five-second timeout into the whole budget.
    /// <para>
    /// <c>GIT_CONFIG_NOSYSTEM</c> was here and is deliberately not: see
    /// <see cref="PinnedSettings"/>. Discarding the machine's configuration took
    /// <c>core.autocrlf</c> with it and made every diff on Windows a whole-file
    /// rewrite.
    /// </para>
    /// </remarks>
    private static void ApplyDeterministicEnvironment(ProcessStartInfo start)
    {
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_PAGER"] = "cat";
        start.Environment["LC_ALL"] = "C";
        start.Environment["LANG"] = "C";
        start.Environment["TZ"] = "UTC";
    }

    private static GitResult Execute(ProcessStartInfo start)
    {
        using var process = Process.Start(start)
            ?? throw new FileNotFoundException("git could not be started");

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var truncated = false;

        // Read both streams concurrently. Reading one to completion first deadlocks
        // as soon as the other fills its pipe buffer, which a large diff does easily.
        var outTask = Task.Run(() => ReadCapped(process.StandardOutput, stdout, ref truncated));
        var errTask = Task.Run(() => stderr.Append(process.StandardError.ReadToEnd()));

        if (!process.WaitForExit((int)Timeout.TotalMilliseconds))
        {
            TryKill(process);
            return new GitResult(GitOutcome.TimedOut, stdout.ToString(), stderr.ToString(), truncated);
        }

        Task.WaitAll([outTask, errTask], Timeout);

        return new GitResult(
            process.ExitCode == 0 ? GitOutcome.Succeeded : GitOutcome.Failed,
            stdout.ToString(),
            stderr.ToString(),
            truncated);
    }

    private static void ReadCapped(TextReader reader, StringBuilder into, ref bool truncated)
    {
        var buffer = new char[8192];
        int read;

        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (into.Length + read > MaxOutputBytes)
            {
                into.Append(buffer, 0, Math.Max(0, MaxOutputBytes - into.Length));
                truncated = true;

                // Keep draining so the child is never blocked writing into a full pipe.
                while (reader.Read(buffer, 0, buffer.Length) > 0)
                {
                }

                return;
            }

            into.Append(buffer, 0, read);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // Already gone. Nothing to do, and nothing worth failing the analysis over.
        }
    }
}
