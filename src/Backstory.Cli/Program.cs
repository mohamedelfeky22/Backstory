using Backstory.Analysis;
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

    private static int Main(string[] args)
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

            var result = AnalysisPipeline.Run(new AnalysisOptions
            {
                ProjectRoot = options.ProjectRoot,
                Input = input,
                Context = options.Context,
                Now = now,
                IncludeGit = !options.NoGit,
                RecencyWindow = options.RecencyWindow,
            });

            if (options.AsJson)
            {
                JsonRenderer.Write(Console.Out, result);
            }
            else
            {
                TextRenderer.Write(Console.Out, result, now);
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

    private static void WriteUsage()
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine("backstory - see the source behind an error");
        Console.Error.WriteLine();
        Console.Error.WriteLine("usage:");
        Console.Error.WriteLine("  dotnet test 2>&1 | backstory --project .");
        Console.Error.WriteLine("  backstory --input crash.txt --project D:/Projects/App");
        Console.Error.WriteLine();
        Console.Error.WriteLine("options:");
        Console.Error.WriteLine("  --project <path>   project root to resolve frames against (default: .)");
        Console.Error.WriteLine("  --input <path>     read captured output from a file instead of stdin");
        Console.Error.WriteLine("  --json             emit the machine-readable document");
        Console.Error.WriteLine("  --context <n>      source lines either side of the failing line (default: 10)");
        Console.Error.WriteLine("  --version          print version and exit");
        Console.Error.WriteLine();
        Console.Error.WriteLine("There is deliberately no flag to disable redaction (Principle VIII).");
    }
}
