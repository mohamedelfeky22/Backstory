using System.Globalization;
using System.Text;
using System.Text.Json;
using Backstory.Agent;
using Backstory.Analysis;
using Backstory.Brief;
using Backstory.Briefs;
using Backstory.Domain;
using Backstory.Git;
using Backstory.Memory;
using Backstory.Resolution;

namespace Backstory.Ui.Handlers;

/// <summary>The run surface: start, poll, stop.</summary>
/// <remarks>
/// This is step 4 arriving, and the line it must not cross is Principle II's: Backstory
/// starts the agent, streams what it writes, and reads the working tree afterwards to see
/// what changed. It composes no patch and applies none. Every edit in the project after a
/// run is the agent's own, made under the agent's approval flow.
/// <para>
/// The clock is read here, at the delivery edge, once per operation, and passed inward —
/// the same rule the analysis follows.
/// </para>
/// </remarks>
public sealed class RunHandler(UiState state)
{
    private readonly UiState _state = state;

    /// <summary>`POST /api/run` — compose the brief, record the send, start the agent.</summary>
    public HandlerResponse Start(string? raw)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        if (raw is null)
        {
            return HandlerResponse.Error(413, "that is larger than Backstory will read in one go.");
        }

        long caseId;
        string? note;

        try
        {
            using var document = JsonDocument.Parse(raw);
            var element = document.RootElement;

            if (!element.TryGetProperty("case_id", out var id) || !id.TryGetInt64(out caseId))
            {
                return HandlerResponse.Error(400, "that request named no case.");
            }

            note = element.TryGetProperty("note", out var given) ? given.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        if (_state.Runs.ForCase(caseId) is { } live)
        {
            // One run at a time per case (FR-021). Two agents editing one working tree is
            // a class of bug this product exists to avoid creating, so a second start is
            // refused with a reason rather than queued.
            return HandlerResponse.Json(409,
                $"{{\"error\":\"that case already has a run in progress.\",\"run_id\":{live.RunId}}}");
        }

        using var store = new CaseStore(_state.StorePath);

        if (store.Runs.ReadProfile(root) is not { } profile)
        {
            return HandlerResponse.Error(400, "no agent is configured, so there is nothing to send to.");
        }

        var text = store.History.FindCaseInput(root, caseId);

        if (string.IsNullOrWhiteSpace(text))
        {
            return HandlerResponse.Error(404, "no such case in this project.");
        }

        return Launch(root, caseId, profile, text, note, store);
    }

    private HandlerResponse Launch(
        string root,
        long caseId,
        AgentProfile profile,
        string text,
        string? note,
        CaseStore store)
    {
        var now = DateTimeOffset.UtcNow;

        AnalysisResult result;

        try
        {
            result = AnalysisPipeline.Run(new AnalysisOptions
            {
                ProjectRoot = root,
                Input = text,
                Now = now,
                IncludeGit = true,

                // Read history, write nothing. The developer is looking at this analysis
                // already, so recording a second case for pressing a button would inflate
                // every count the store is later asked about — but the recall must still
                // happen, because carrying what fixed this last time to the agent (FR-034)
                // is most of what case memory is for.
                IncludeMemory = true,
                RecordCase = false,
                StorePath = _state.StorePath,
            });
        }
        catch (ProjectRootException ex)
        {
            return HandlerResponse.Error(400, ex.Message);
        }

        var brief = BriefComposer.Compose(new BriefInput
        {
            Result = result,
            Now = now,
            PriorOccurrence = result.PriorOccurrence,

            // A follow-up note is content, not configuration (FR-048). It travels inside
            // the untrusted block under the standing preamble, like everything else the
            // brief carries — the preamble is not user-editable, and this is where that
            // would first stop being true.
            FollowUpNote = note,
        });

        // Section 6.2 puts the brief at `.backstory/briefs/<case-id>.md` so that an agent
        // which prefers reading a file can be pointed at one. Written through
        // `Backstory.Briefs`, whose only job this is and whose path guard refuses anything
        // outside `.backstory/` — the interface itself may not write a file at all.
        string briefPath;

        try
        {
            briefPath = BriefWriter.Write(root, caseId.ToString(CultureInfo.InvariantCulture), brief.Markdown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A brief that cannot be filed is not a reason to refuse the run: standard
            // input is the default delivery and needs no file. Only a profile that asked
            // for the path is actually blocked, and it is told why.
            briefPath = string.Empty;

            if (profile.Args.Any(a => a.Contains(AgentInvocationBuilder.BriefPathPlaceholder, StringComparison.Ordinal)))
            {
                return HandlerResponse.Error(422,
                    "this agent reads the brief from a file, and the file could not be written: " + ex.Message);
            }
        }

        var invocation = AgentInvocationBuilder.Build(profile, root, brief.Markdown, briefPath);

        if (!invocation.Ok)
        {
            return HandlerResponse.Error(422, invocation.Problem switch
            {
                InvocationProblem.BriefTooLongForCommandLine =>
                    $"this brief is {brief.EstimatedTokens} tokens, which will not fit on a command line. "
                    + "Lower the budget, or configure the agent to take the brief on standard input.",
                _ => "that agent profile uses more than one brief placeholder.",
            });
        }

        // Recorded before the process starts: the row is the record of what was SENT, and
        // a run recorded only on completion would have nothing to show for an agent that
        // never started — exactly the case a developer wants explained.
        var runId = store.Runs.Start(caseId, profile.Label, brief.Markdown, brief.EstimatedTokens, brief.RedactionCount, now);

        if (runId is not { } id)
        {
            return HandlerResponse.Error(500, "the run could not be recorded, so it was not started.");
        }

        var before = WorkingTreeSnapshot.Take(root);
        var process = AgentProcess.Start(invocation, out var failure);

        if (process is null)
        {
            store.Runs.Complete(id, RunOutcome.FailedToStart, null, null, null, null, now);
            return HandlerResponse.Error(502, failure ?? "that agent could not be started.");
        }

        _state.Runs.TryAdd(new LiveRun
        {
            RunId = id,
            CaseId = caseId,
            AgentLabel = profile.Label,
            Process = process,
            Before = before,
            ProjectRoot = root,
            StartedAt = now,
            EstimatedTokens = brief.EstimatedTokens,
            RedactionCount = brief.RedactionCount,
            ErrorType = result.Error?.Type,
        });

        var body = new StringBuilder("{\"run_id\":").Append(id)
            .Append(",\"agent_label\":").Append(JsonText.Escape(profile.Label))
            .Append(",\"started_at\":").Append(JsonText.Escape(now.ToString("yyyy-MM-ddTHH:mm:ssZ")))
            .Append(",\"estimated_tokens\":").Append(brief.EstimatedTokens)
            .Append(",\"within_budget\":").Append(brief.WithinBudget ? "true" : "false")
            .Append(",\"redaction_count\":").Append(brief.RedactionCount)
            .Append('}');

        return HandlerResponse.Json(200, body.ToString());
    }

    /// <summary>`GET /api/run/{id}?from=` — the poll, and the heartbeat.</summary>
    /// <remarks>
    /// Polling rather than a push transport, because the request guard requires a session
    /// token in a header and <c>EventSource</c> cannot send one. Adopting server-sent
    /// events would mean exempting exactly one endpoint from the token check — the one
    /// that streams a subprocess's output, which is the last one that should be the
    /// exception.
    /// </remarks>
    public HandlerResponse Poll(string path, string? fromText)
    {
        if (!TryReadId(path, out var runId))
        {
            return HandlerResponse.Error(404, "no such run.");
        }

        if (_state.Runs.ById(runId) is not { } run)
        {
            return HandlerResponse.Error(404, "no such run.");
        }

        _ = long.TryParse(fromText, out var from);

        var window = run.Process.Output.Read(from);
        var ended = run.Process.HasExited;

        if (ended && !run.Recorded)
        {
            Record(run);
        }

        RunOutcome? outcome = ended ? OutcomeOf(run) : null;

        var body = new StringBuilder("{\"run_id\":").Append(run.RunId)
            .Append(",\"state\":").Append(JsonText.Escape(ended ? "ended" : "running"))
            .Append(",\"outcome\":").Append(outcome is null ? "null" : JsonText.Escape(Wire(outcome.Value)))
            .Append(",\"exit_code\":").Append(run.Process.ExitCode?.ToString() ?? "null")
            .Append(",\"from\":").Append(window.From)
            .Append(",\"next\":").Append(window.Next)
            .Append(",\"dropped_bytes\":").Append(window.DroppedBytes)
            .Append(",\"output\":").Append(JsonText.Escape(window.Text))
            .Append('}');

        return HandlerResponse.Json(200, body.ToString());
    }

    /// <summary>`POST /api/run/{id}/stop` — kill the tree, then answer.</summary>
    /// <remarks>
    /// Returns after the tree is gone rather than after the signal is sent, so AC-10's
    /// one second is measurable from the caller's side rather than being a claim about
    /// what happens next.
    /// </remarks>
    public HandlerResponse Stop(string path)
    {
        if (!TryReadId(path, out var runId) || _state.Runs.ById(runId) is not { } run)
        {
            return HandlerResponse.Error(404, "no such run.");
        }

        run.WasStopped = true;
        run.Process.Stop();
        Record(run);

        return HandlerResponse.Empty(204);
    }

    /// <summary>Writes the ending into the run's row, and composes the result.</summary>
    private void Record(LiveRun run)
    {
        if (run.Recorded)
        {
            return;
        }

        run.Recorded = true;

        var now = DateTimeOffset.UtcNow;
        var after = WorkingTreeSnapshot.Take(run.ProjectRoot);
        var changed = after.ChangedSince(run.Before);

        var observed = new List<ObservedChange>(changed.Count);
        var diff = new StringBuilder();

        foreach (var relative in changed)
        {
            // Read from the working tree, never composed. An agent's account of its own
            // edits can be wrong without lying — an edit that failed, a change it
            // reverted — and reading the tree makes the diff true by construction.
            var isNew = after.IsUntracked(relative);
            var text = isNew ? string.Empty : WorkingTreeSnapshot.DiffFor(run.ProjectRoot, relative);

            observed.Add(new ObservedChange(
                relative,
                Path.Combine(run.ProjectRoot, relative.Replace('/', Path.DirectorySeparatorChar)),
                isNew,
                text.Length > 0 ? text : null));

            if (text.Length > 0)
            {
                diff.Append(text).Append('\n');
            }
        }

        var output = run.Process.Output.Snapshot();
        var outcome = OutcomeOf(run);

        using var store = new CaseStore(_state.StorePath);

        store.Runs.Complete(
            run.RunId,
            outcome,
            run.Process.ExitCode,
            output.Length > 0 ? output : null,
            diff.Length > 0 ? diff.ToString() : null,
            ExplanationExtractor.Extract(output),
            now);

        run.Solution = SolutionComposer.Compose(
            run.CaseId,
            new SolutionRun
            {
                Id = run.RunId,
                AgentLabel = run.AgentLabel,
                Outcome = outcome,
                ExitCode = run.Process.ExitCode,
                StartedAt = run.StartedAt,
                EndedAt = now,
                EstimatedTokens = run.EstimatedTokens,
                RedactionCount = run.RedactionCount,
                DroppedBytes = run.Process.Output.DroppedChars,
            },
            run.ErrorType,
            observed,
            output);
    }

    /// <summary>
    /// `GET /api/run/{id}/sent` — exactly what left the machine.
    /// </summary>
    /// <remarks>
    /// Principle VII: <b>"The privacy state MUST be visible at all times, with a
    /// click-through record of exactly what was sent once a brief leaves the machine."</b>
    /// The indicator is the visible half; this is the click-through, and without it the
    /// principle was satisfied in the database and not in the product — the bytes were
    /// faithfully recorded and no part of the interface could reach them.
    /// <para>
    /// Read from the store rather than from the live session, so it survives the run
    /// ending, the window closing and the host restarting. It is scoped to the project, so
    /// a run id from another codebase is absent rather than refused.
    /// </para>
    /// </remarks>
    public HandlerResponse Sent(string path)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        if (!TryReadId(path, out var runId))
        {
            return HandlerResponse.Error(404, "no such run.");
        }

        using var store = new CaseStore(_state.StorePath);

        if (store.History.FindRun(root, runId) is not { } run)
        {
            return HandlerResponse.Error(404, "no such run in this project.");
        }

        var body = new StringBuilder("{\"run_id\":").Append(run.Id)
            .Append(",\"agent_label\":").Append(run.AgentLabel is null ? "null" : JsonText.Escape(run.AgentLabel))
            .Append(",\"sent_at\":").Append(JsonText.Escape(run.StartedAt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)))
            .Append(",\"estimated_tokens\":").Append(run.EstimatedTokens)
            .Append(",\"redaction_count\":").Append(run.RedactionCount)
            .Append(",\"markdown\":").Append(JsonText.Escape(run.BriefText))
            .Append('}');

        return HandlerResponse.Json(200, body.ToString());
    }

    /// <summary>`GET /api/run/{id}/solution` — the result, once the run has ended.</summary>
    public HandlerResponse Solution(string path)
    {
        if (!TryReadId(path, out var runId) || _state.Runs.ById(runId) is not { } run)
        {
            return HandlerResponse.Error(404, "no such run.");
        }

        if (!run.Process.HasExited)
        {
            return HandlerResponse.Error(409, "that run is still going.");
        }

        Record(run);

        return run.Solution is { } solution
            ? HandlerResponse.Json(200, JsonSerializer.Serialize(solution, AnalysisJsonContext.Default.SolutionDocument))
            : HandlerResponse.Error(404, "that run has no result to show.");
    }

    /// <summary>
    /// `POST /api/run/{id}/follow-up` — hand it back, with a note.
    /// </summary>
    /// <remarks>
    /// A <b>new</b> run, not a resumed conversation. Backstory holds no conversation state
    /// and does not reconnect to a finished process; the note travels in the next brief, in
    /// the same working directory. The previous run's record is untouched, so what was sent
    /// and what came back stays exactly as it was.
    /// </remarks>
    public HandlerResponse FollowUp(string path, string? raw)
    {
        if (!TryReadId(path, out var runId) || _state.Runs.ById(runId) is not { } run)
        {
            return HandlerResponse.Error(404, "no such run.");
        }

        if (raw is null)
        {
            return HandlerResponse.Error(413, "that is larger than Backstory will read in one go.");
        }

        string? note;

        try
        {
            using var document = JsonDocument.Parse(raw);
            note = document.RootElement.TryGetProperty("note", out var given) ? given.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            return HandlerResponse.Error(400, "a follow-up needs something to say.");
        }

        return Start($"{{\"case_id\":{run.CaseId},\"note\":{JsonText.Escape(note)}}}");
    }

    private static RunOutcome OutcomeOf(LiveRun run) => run.WasStopped
        ? RunOutcome.Stopped
        : run.Process.ExitCode == 0
            ? RunOutcome.Completed
            : RunOutcome.Failed;

    private static string Wire(RunOutcome outcome) => outcome switch
    {
        RunOutcome.Completed => "completed",
        RunOutcome.Failed => "failed",
        RunOutcome.Stopped => "stopped",
        _ => "failed_to_start",
    };

    /// <summary>Reads the run id out of `/api/run/{id}` or `/api/run/{id}/stop`.</summary>
    private static bool TryReadId(string path, out long runId)
    {
        runId = 0;

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // api / run / {id} [ / stop ]
        return segments.Length >= 3 && long.TryParse(segments[2], out runId);
    }
}
