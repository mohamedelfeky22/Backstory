using System.Globalization;
using Backstory.Domain;

namespace Backstory.Agent;

/// <summary>What was observed of one file during a run, before it becomes a document.</summary>
/// <remarks>
/// Supplied by the caller because reading a working tree is Git's job and this project has
/// no business knowing about repositories. The composer assembles; it does not look.
/// </remarks>
public readonly record struct ObservedChange(string Path, string AbsolutePath, bool IsNew, string? Diff);

/// <summary>Turns a finished run into the result a developer reads.</summary>
/// <remarks>
/// Pure: facts in, document out, no I/O and no clock. That is what lets the two rules this
/// type exists to keep be tested from a string.
/// <list type="number">
/// <item><b>The summary is composed from facts, never from prose.</b> The error type, how
/// the run ended, how many files changed. Reading the agent's own words to decide what to
/// say about them would be the inference Principle I forbids.</item>
/// <item><b>The diff is observed, never authored.</b> Nothing here builds a patch; it
/// receives what Git reported and counts its lines. Backstory writing to source is a build
/// error before it is a bug.</item>
/// </list>
/// </remarks>
public static class SolutionComposer
{
    /// <summary>Beyond this a diff is a file dump rather than a change to read.</summary>
    public const int MaxDiffChars = 64 * 1024;

    public static SolutionDocument Compose(
        long caseId,
        SolutionRun run,
        string? errorType,
        IReadOnlyList<ObservedChange> observed,
        string? output)
    {
        var notices = new List<SolutionNotice>();
        var files = new List<ChangedFile>();

        foreach (var change in observed)
        {
            var diff = change.Diff;
            var truncated = false;

            if (diff is { Length: > MaxDiffChars })
            {
                diff = diff[..MaxDiffChars];
                truncated = true;
            }

            var (added, removed) = Count(diff);

            files.Add(new ChangedFile
            {
                Path = change.Path,
                AbsolutePath = change.AbsolutePath,
                IsNew = change.IsNew,
                LinesAdded = added,
                LinesRemoved = removed,
                Diff = diff,
            });

            if (truncated)
            {
                notices.Add(new SolutionNotice
                {
                    Kind = SolutionNoticeKind.DiffTooLarge,
                    Message = $"The change to {change.Path} was larger than Backstory shows in one view.",
                });
            }
            else if (!change.IsNew && string.IsNullOrEmpty(change.Diff))
            {
                // Git saw the file differ but could not describe how. Saying so beats an
                // empty panel that reads as "nothing happened here".
                notices.Add(new SolutionNotice
                {
                    Kind = SolutionNoticeKind.DiffUnavailable,
                    Message = $"{change.Path} changed, but the change could not be rendered as a diff.",
                });
            }
        }

        // Sorted because this list is rendered and dictionary order is not guaranteed.
        // Determinism is a style rule here, not just a test.
        files.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));

        var explanation = ExplanationExtractor.Extract(output);

        if (explanation is null && run.Outcome is RunOutcome.Completed or RunOutcome.Failed)
        {
            notices.Add(new SolutionNotice
            {
                Kind = SolutionNoticeKind.NoExplanation,
                Message = "The agent finished without saying anything that reads as an explanation.",
            });
        }

        if (files.Count == 0)
        {
            notices.Add(new SolutionNotice
            {
                Kind = SolutionNoticeKind.NoChanges,
                Message = "Nothing in the project changed during this run.",
            });
        }

        if (run.Outcome == RunOutcome.Stopped)
        {
            notices.Add(new SolutionNotice
            {
                Kind = SolutionNoticeKind.RunIncomplete,
                Message = "This run was stopped, so the work is incomplete. Anything the agent had "
                    + "already changed is still on disk — Backstory does not undo an agent's edits.",
            });
        }

        if (run.DroppedBytes > 0)
        {
            notices.Add(new SolutionNotice
            {
                Kind = SolutionNoticeKind.OutputDropped,
                Message = $"{run.DroppedBytes} characters of earlier output were dropped to stay "
                    + "inside the 2 MB this run may hold.",
            });
        }

        return new SolutionDocument
        {
            CaseId = caseId,
            Run = run,
            Summary = Summarise(run, errorType, files.Count),
            ChangedFiles = files,
            Explanation = explanation,
            Notices = notices,
        };
    }

    /// <summary>
    /// One line, from facts Backstory already holds.
    /// </summary>
    /// <remarks>
    /// Every clause here is something the product knows independently of what the agent
    /// said: which error the case is about, how the process ended, and how many files
    /// differ. It never reads the explanation to decide what to claim — an agent that says
    /// "fixed!" while changing nothing gets a summary saying nothing changed.
    /// </remarks>
    private static string Summarise(SolutionRun run, string? errorType, int changedCount)
    {
        var subject = string.IsNullOrWhiteSpace(errorType) ? "The captured failure" : errorType;

        var ending = run.Outcome switch
        {
            RunOutcome.Completed => "finished",
            RunOutcome.Failed => $"exited with an error{(run.ExitCode is { } code ? $" (exit {code})" : string.Empty)}",
            RunOutcome.Stopped => "was stopped",
            _ => "could not be started",
        };

        var changes = changedCount switch
        {
            0 => "no files changed",
            1 => "1 file changed",
            _ => string.Create(CultureInfo.InvariantCulture, $"{changedCount} files changed"),
        };

        return $"{subject} — {run.AgentLabel} {ending}, {changes}.";
    }

    /// <summary>Counts the added and removed lines of a unified diff.</summary>
    /// <remarks>
    /// A <c>+++</c> or <c>---</c> line is a file header, not a change, and counting it
    /// would add one phantom line to every file in the view.
    /// </remarks>
    private static (int Added, int Removed) Count(string? diff)
    {
        if (string.IsNullOrEmpty(diff))
        {
            return (0, 0);
        }

        var added = 0;
        var removed = 0;

        foreach (var line in diff.Split('\n'))
        {
            if (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith('+'))
            {
                added++;
            }
            else if (line.StartsWith('-'))
            {
                removed++;
            }
        }

        return (added, removed);
    }
}
