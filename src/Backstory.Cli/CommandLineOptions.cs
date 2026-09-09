using System.Globalization;
using Backstory.Analysis;
using Backstory.Domain;

namespace Backstory.Cli;

/// <summary>Options parsed from the command line.</summary>
/// <remarks>
/// Hand-rolled rather than taking a parsing library. The surface is six flags, and a
/// dependency here would have to be audited for reflection use anyway - Native AOT
/// tolerates very little of it.
/// <para>
/// Note the absence of a flag to disable redaction. Principle VIII admits no
/// exception, so no bypass is offered. See contracts/cli.md.
/// </para>
/// </remarks>
internal sealed record CommandLineOptions
{
    internal string ProjectRoot { get; init; } = ".";

    internal string? InputPath { get; init; }

    internal bool AsJson { get; init; }

    internal int Context { get; init; } = Limits.DefaultContext;

    internal bool ShowVersion { get; init; }

    /// <summary>Skip Git evidence entirely.</summary>
    internal bool NoGit { get; init; }

    /// <summary>How far back to look for commits.</summary>
    internal TimeSpan RecencyWindow { get; init; } = TimeSpan.FromDays(7);

    /// <summary>Generate the brief, print it, and write it under .backstory/briefs/.</summary>
    internal bool Brief { get; init; }

    /// <summary>Token budget for the brief.</summary>
    internal int Budget { get; init; } = Backstory.Brief.TokenEstimator.DefaultBudget;

    /// <summary>Extra literals and patterns to redact. Additive only.</summary>
    internal string? DenyListPath { get; init; }

    /// <summary>Skip the case store entirely: neither read nor written.</summary>
    internal bool NoMemory { get; init; }

    /// <summary>Mark the matching case solved and exit.</summary>
    internal bool MarkSolved { get; init; }

    /// <summary>Serve the local interface instead of analysing one paste.</summary>
    internal bool Serve { get; init; }

    /// <summary>
    /// The developer's own command, when they wrapped one: `bst dotnet test`.
    /// </summary>
    /// <remarks>
    /// Empty for every other invocation. The first element is the program and the rest are
    /// its arguments, exactly as typed — Backstory adds nothing, and FR-044 makes that a
    /// requirement rather than a courtesy.
    /// </remarks>
    internal IReadOnlyList<string> WrappedCommand { get; init; } = [];

    internal bool IsWrapping => WrappedCommand.Count > 0;

    internal string? Error { get; init; }

    /// <summary>Turns the command surface into the analysis request it describes.</summary>
    /// <remarks>
    /// The one place the flags become behaviour, so that what <c>--mark-solved</c>
    /// implies about the other two stages is stated once and can be tested, rather
    /// than living inside the entry point where only a full CLI run could reach it.
    /// </remarks>
    internal AnalysisOptions ToAnalysisOptions(
        string input, DateTimeOffset now, IReadOnlyList<string> denyList) => new()
    {
        ProjectRoot = ProjectRoot,
        Input = input,
        Context = Context,
        Now = now,
        RecencyWindow = RecencyWindow,
        DenyList = denyList,

        // Marking a case solved needs the error's signature and nothing else. Git
        // evidence would be gathered, spawning a subprocess per implicated file, and
        // then thrown away.
        IncludeGit = !NoGit && !MarkSolved,

        // And it must not record. A developer running --mark-solved is saying the
        // error is finished, not that it has just happened again: recording first and
        // marking second added an occurrence on every invocation, so the count of how
        // often an error struck grew by one each time somebody declared it fixed.
        IncludeMemory = !NoMemory && !MarkSolved,
    };

    internal static CommandLineOptions Parse(string[] args)
    {
        var options = new CommandLineOptions();

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                // contracts/cli.md specifies "backstory analyze [flags]". V1 has one
                // operation, so the verb is optional: both forms work, and Week 4 can
                // add sibling verbs without breaking either.
                case "analyze" when i == 0:
                    break;

                // The desktop app and the CLI are one binary sharing one core, which is
                // what the constitution requires. The verb is how they differ.
                case "serve" when i == 0:
                    options = options with { Serve = true };
                    break;

                case "--project":
                    if (++i >= args.Length)
                    {
                        return options with { Error = "--project needs a path" };
                    }

                    options = options with { ProjectRoot = args[i] };
                    break;

                case "--input":
                    if (++i >= args.Length)
                    {
                        return options with { Error = "--input needs a path" };
                    }

                    options = options with { InputPath = args[i] };
                    break;

                case "--context":
                    if (++i >= args.Length ||
                        !int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out var context))
                    {
                        return options with { Error = "--context needs a positive number" };
                    }

                    options = options with { Context = context };
                    break;

                case "--brief":
                    options = options with { Brief = true };
                    break;

                case "--budget":
                    if (++i >= args.Length ||
                        !int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out var budget) ||
                        budget <= 0)
                    {
                        return options with { Error = "--budget needs a positive number of tokens" };
                    }

                    options = options with { Budget = budget };
                    break;

                case "--deny-list":
                    if (++i >= args.Length)
                    {
                        return options with { Error = "--deny-list needs a path" };
                    }

                    options = options with { DenyListPath = args[i] };
                    break;

                case "--no-memory":
                    options = options with { NoMemory = true };
                    break;

                case "--mark-solved":
                    options = options with { MarkSolved = true };
                    break;

                case "--no-git":
                    options = options with { NoGit = true };
                    break;

                case "--since":
                    if (++i >= args.Length || !TryParseWindow(args[i], out var window))
                    {
                        return options with { Error = "--since needs a duration such as 7d, 48h or 30m" };
                    }

                    options = options with { RecencyWindow = window };
                    break;

                case "--json":
                    options = options with { AsJson = true };
                    break;

                case "--version":
                    options = options with { ShowVersion = true };
                    break;

                case "--help":
                case "-h":
                    return options with { Error = "showing usage" };

                // Everything from here is the developer's command, not Backstory's. It is
                // taken verbatim — including anything that looks like one of the flags
                // above, because `bst dotnet test --json` means dotnet's --json.
                case "--":
                    return options with { WrappedCommand = args[(i + 1)..] };

                default:
                    // A leading token that is not a flag and not a known verb is the
                    // command the developer wants wrapped: `bst dotnet test`. An unknown
                    // *option* is still an error, because a mistyped --projekt should say
                    // so rather than being run as a program.
                    if (i == 0 && !args[i].StartsWith('-'))
                    {
                        return options with { WrappedCommand = args };
                    }

                    return options with { Error = $"unknown option {args[i]}" };
            }
        }

        return options;
    }

    /// <summary>
    /// Parses a short duration: 7d, 48h, 30m. Deliberately small - a recency window
    /// is a handful of shapes, and a general duration parser would be more surface
    /// than the feature needs.
    /// </summary>
    private static bool TryParseWindow(string text, out TimeSpan window)
    {
        window = default;

        if (text.Length < 2)
        {
            return false;
        }

        if (!int.TryParse(text[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
        {
            return false;
        }

        window = char.ToLowerInvariant(text[^1]) switch
        {
            'd' => TimeSpan.FromDays(amount),
            'h' => TimeSpan.FromHours(amount),
            'm' => TimeSpan.FromMinutes(amount),
            _ => default,
        };

        return window != default;
    }
}
