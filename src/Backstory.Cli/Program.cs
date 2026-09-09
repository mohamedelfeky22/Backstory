using System.Globalization;
using Backstory.Analysis;
using Backstory.Brief;
using Backstory.Briefs;
using Backstory.Resolution;

namespace Backstory.Cli;

/// <summary>
/// Resolves a captured error to the source that produced it.
/// </summary>
/// <remarks>
/// Layer: delivery. The only project that reads options, touches the console, or
/// sets an exit code. Everything inner returns values and lets this layer decide
/// what they mean to a user.
/// </remarks>
internal static class Program
{
    private const string Version = "0.2.0-dev";

    // Exit codes, fixed by contracts/cli.md. 1 and 2 are deliberately distinct:
    // "ran fine, found nothing" and "could not run" are different answers, and the
    // Week 4 CLI wrapper needs to tell them apart to decide whether to open a case.
    private const int ExitResolved = 0;
    private const int ExitNoSuspects = 1;
    private const int ExitUsage = 2;

    /// <summary>
    /// The entry point, and the exit codes are a contract.
    /// </summary>
    /// <remarks>
    /// Internal rather than private so <c>ExitCodeTests</c> can call it. `contracts/cli.md`
    /// fixes 0, 1 and 2 and says they may not change without a schema version bump, and
    /// until Week 3's review nothing exercised them — the distinction the contract calls
    /// deliberate rested on nobody editing this method carelessly.
    /// <para>
    /// Accessibility does not affect entry-point selection, so this costs nothing at run
    /// time.
    /// </para>
    /// </remarks>
    internal static int Main(string[] args)
    {
        var options = CommandLineOptions.Parse(args);

        if (options.ShowVersion)
        {
            Console.Out.WriteLine($"backstory {Version}");
            return ExitResolved;
        }

        if (options.Error is not null)
        {
            Console.Error.WriteLine($"backstory: {options.Error}");
            WriteUsage();
            return ExitUsage;
        }

        if (options.IsWrapping)
        {
            return RunWrapped(options);
        }

        if (options.Serve)
        {
            try
            {
                return ServeCommand.Run();
            }
            catch (Ui.LocalHostException ex)
            {
                Console.Error.WriteLine($"backstory: {ex.Message}");
                return ExitUsage;
            }
        }

        string? input;
        try
        {
            input = InputReader.TryRead(options.InputPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"backstory: {ex.Message}");
            return ExitUsage;
        }

        if (input is null)
        {
            Console.Error.WriteLine("backstory: nothing to analyse. Pipe output in, or pass --input.");
            WriteUsage();
            return ExitUsage;
        }

        try
        {
            // The one clock read in the program. Everything inward is told the
            // instant rather than asking for it, which is what keeps the analysis
            // deterministic (FR-035) and stops a slow run reporting two different
            // "now"s in the same output.
            var now = DateTimeOffset.UtcNow;

            var result = AnalysisPipeline.Run(
                options.ToAnalysisOptions(input, now, ReadDenyList(options.DenyListPath)));

            if (options.MarkSolved)
            {
                return MarkSolved(result, now);
            }

            if (options.Brief)
            {
                EmitBrief(options, result, now);
            }
            else if (options.AsJson)
            {
                JsonRenderer.Write(Console.Out, result);
            }
            else
            {
                TextRenderer.Write(Console.Out, result, now, gitSkipped: options.NoGit);
            }

            return result.ResolvedCount == 0 ? ExitNoSuspects : ExitResolved;
        }
        catch (ProjectRootException ex)
        {
            Console.Error.WriteLine($"backstory: {ex.Message}");
            Console.Error.WriteLine("hint: --project must point at the root of the project the error came from.");
            return ExitUsage;
        }
    }

    /// <summary>
    /// `bst &lt;command&gt;` — the second input mode of Build Spec Section 4.2.
    /// </summary>
    /// <remarks>
    /// <b>Invisible when the command succeeds.</b> Output and exit code pass through
    /// untouched, nothing is captured, and the case store is not opened — which is what
    /// makes this safe to put in front of a command somebody runs fifty times a day.
    /// <para>
    /// <b>On failure it captures, analyses, and prints where to read the case.</b> It
    /// starts nothing: not the interface, not a browser. Section 4.2's "opened in
    /// Backstory" is a printed line, because a command-scoped process must not leave a
    /// longer-lived one behind — Principle IV, and the same answer Week 3 gave when it
    /// declined to open a browser.
    /// </para>
    /// <para>
    /// The exit code is always the command's own. A developer's script that checks it must
    /// not learn that Backstory was in the way.
    /// </para>
    /// </remarks>
    private static int RunWrapped(CommandLineOptions options)
    {
        var command = options.WrappedCommand[0];
        var args = options.WrappedCommand.Skip(1).ToArray();

        var run = Wrapper.WrappedCommand.Run(
            command, args, Directory.GetCurrentDirectory(), Console.Out, Console.Error);

        if (!run.Failed)
        {
            return run.ExitCode;
        }

        if (string.IsNullOrWhiteSpace(run.Output))
        {
            // It failed silently. There is nothing to analyse and nothing worth recording,
            // and inventing a case for an empty capture would be a row that explains
            // nothing.
            Console.Error.WriteLine($"backstory: exit {run.ExitCode} - nothing was captured to analyse.");
            return run.ExitCode;
        }

        try
        {
            // The one clock read in this path, at the edge, passed inward.
            var now = DateTimeOffset.UtcNow;

            var result = AnalysisPipeline.Run(new AnalysisOptions
            {
                ProjectRoot = options.ProjectRoot,
                Input = run.Output,
                Now = now,
                Context = options.Context,
                RecencyWindow = options.RecencyWindow,
                IncludeGit = !options.NoGit,
                IncludeMemory = !options.NoMemory,
                DenyList = ReadDenyList(options.DenyListPath),
            });

            Report(run, result);
        }
        catch (Exception ex) when (ex is ProjectRootException or IOException or UnauthorizedAccessException)
        {
            // The command's failure is the developer's problem; Backstory failing to
            // analyse it is Backstory's, and it must not change the answer they get.
            Console.Error.WriteLine($"backstory: exit {run.ExitCode} - captured, but not analysed: {ex.Message}");
        }

        return run.ExitCode;
    }

    /// <summary>The one line Section 4.2 prints, and nothing more.</summary>
    private static void Report(Wrapper.CapturedRun run, Domain.AnalysisResult result)
    {
        var lines = run.Output.AsSpan().Count('\n') + 1;
        var note = new System.Text.StringBuilder();

        note.Append(CultureInfo.InvariantCulture, $"exit {run.ExitCode} - captured {lines} lines");

        if (run.Truncated)
        {
            note.Append(" (truncated)");
        }

        if (result.CaseId is { } caseId)
        {
            // Where to read it. Backstory prints; it does not launch. The developer starts
            // the interface themselves if it is not already running.
            note.Append(CultureInfo.InvariantCulture, $" -> case {caseId}, run `backstory serve` to read it");
        }
        else
        {
            note.Append(" -> not recorded, so there is nothing to reopen");
        }

        Console.Error.WriteLine($"backstory: {note}");
    }

    /// <summary>
    /// Composes the brief, prints it, and writes it beside the project.
    /// </summary>
    /// <remarks>
    /// Printed as well as written because Week 2's demonstrable outcome is a complete
    /// brief on stdout, and because a developer with no agent configured should be
    /// able to pipe it wherever they like.
    /// </remarks>
    private static void EmitBrief(CommandLineOptions options, Domain.AnalysisResult result, DateTimeOffset now)
    {
        var brief = BriefComposer.Compose(new BriefInput
        {
            Result = result,
            Now = now,
            Budget = options.Budget,
            PriorOccurrence = result.PriorOccurrence,
        });

        Console.Out.Write(brief.Markdown);

        RecordRun(result, brief, now);

        try
        {
            var path = BriefWriter.Write(
                result.Project.Root,
                BriefWriter.CaseId(result.Error?.Type + "|" + result.Error?.Message),
                brief.Markdown);

            Console.Error.WriteLine($"brief written to {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The brief is already on stdout, which is what the developer asked for.
            // Failing to file a copy is worth reporting and not worth failing over.
            Console.Error.WriteLine($"backstory: could not write the brief to disk: {ex.Message}");
        }

        if (!brief.WithinBudget)
        {
            Console.Error.WriteLine(
                $"backstory: the brief is about {brief.EstimatedTokens} tokens, over the {brief.Budget} budget, "
                + "and could not be reduced further.");
        }
    }

    /// <summary>
    /// Files the brief against the case the analysis recorded.
    /// </summary>
    /// <remarks>
    /// This is the delivery layer's half of FR-016, and it lives here rather than in
    /// the pipeline because the brief does not exist until a user has asked for one.
    /// A run without a brief is not a run: the JSON and text renderings are the
    /// developer reading the analysis themselves, not handing it to an agent.
    /// <para>
    /// The agent columns stay null until Week 4. What is recorded now is what was
    /// handed over and how big it was, which is what makes a later "the brief was
    /// truncated" answerable from the store rather than from memory.
    /// </para>
    /// </remarks>
    private static void RecordRun(Domain.AnalysisResult result, Domain.Brief brief, DateTimeOffset now)
    {
        // Null when the case store is off or was unavailable. Both are already
        // reported; neither is a reason to say anything more here.
        if (result.CaseId is not { } caseId)
        {
            return;
        }

        using var store = new Memory.CaseStore(Memory.CaseStore.DefaultPath());

        if (store.IsAvailable)
        {
            store.RecordRun(caseId, brief.Markdown, brief.EstimatedTokens, brief.RedactionCount, now);
        }
    }

    /// <summary>
    /// Marks every case with this signature in this project as solved.
    /// </summary>
    /// <remarks>
    /// Week 2 has no agent, so a case cannot become solved by anything the product
    /// observes. This is the manual edge that closes the loop, and it is what makes
    /// the solved_before_in_project signal reachable and testable now rather than
    /// waiting for Week 4 to supply a diff and an explanation.
    /// <para>
    /// The analysis still runs, because the signature comes out of parsing the error
    /// and there is no other way to know which case is meant. It runs with Git and
    /// case memory switched off — see
    /// <see cref="CommandLineOptions.ToAnalysisOptions"/> — so that declaring an error
    /// fixed does not first record it as having happened again.
    /// </para>
    /// </remarks>
    private static int MarkSolved(Domain.AnalysisResult result, DateTimeOffset now)
    {
        if (result.Signature is not { } signature)
        {
            Console.Error.WriteLine("backstory: nothing to mark solved - no error was recognised.");
            return ExitNoSuspects;
        }

        using var store = new Memory.CaseStore(Memory.CaseStore.DefaultPath());

        if (!store.IsAvailable)
        {
            Console.Error.WriteLine($"backstory: case memory unavailable: {store.Unavailable}");
            return ExitUsage;
        }

        var updated = store.MarkSolved(result.Project.Root, signature, now);

        Console.Out.WriteLine(updated == 0
            ? "No matching case to mark solved."
            : $"Marked {updated} case(s) solved.");

        return ExitResolved;
    }

    /// <summary>Reads the user's extra redaction entries, if any.</summary>
    /// <remarks>
    /// An unreadable deny list is reported and skipped rather than fatal. The built-in
    /// patterns still apply, so nothing is exposed by continuing - and a developer
    /// mid-incident should not be blocked by a typo in a path.
    /// </remarks>
    private static IReadOnlyList<string> ReadDenyList(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return [];
        }

        try
        {
            return File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"backstory: could not read the deny list {path}: {ex.Message}");
            Console.Error.WriteLine("backstory: continuing with the built-in redaction patterns.");
            return [];
        }
    }

    private static void WriteUsage()
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine("backstory - see the source behind an error");
        Console.Error.WriteLine();
        Console.Error.WriteLine("usage:");
        Console.Error.WriteLine("  backstory serve                     open the analysis view in your browser");
        Console.Error.WriteLine("  dotnet test 2>&1 | backstory --project .");
        Console.Error.WriteLine("  backstory --input crash.txt --project D:/Projects/App");
        Console.Error.WriteLine();
        Console.Error.WriteLine("options:");
        Console.Error.WriteLine("  --project <path>   project root to resolve frames against (default: .)");
        Console.Error.WriteLine("  --input <path>     read captured output from a file instead of stdin");
        Console.Error.WriteLine("  --json             emit the machine-readable document");
        Console.Error.WriteLine("  --brief            compose the agent brief, print it, and write it to .backstory/");
        Console.Error.WriteLine("  --budget <n>       token budget for the brief (default 3000)");
        Console.Error.WriteLine("  --since <7d|48h>   how far back to look for commits (default 7d)");
        Console.Error.WriteLine("  --no-git           skip git evidence entirely");
        Console.Error.WriteLine("  --deny-list <path> extra literals and patterns to redact (additive only)");
        Console.Error.WriteLine("  --no-memory        skip the case store entirely");
        Console.Error.WriteLine("  --mark-solved      mark the matching case solved and exit; records no new occurrence");
        Console.Error.WriteLine("  --context <n>      source lines either side of the failing line (default: 10)");
        Console.Error.WriteLine("  --version          print version and exit");
        Console.Error.WriteLine();
        Console.Error.WriteLine("There is deliberately no flag to disable redaction (Principle VIII).");
    }
}
