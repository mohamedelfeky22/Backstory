using System.Text;
using System.Text.Json;
using Backstory.Analysis;
using Backstory.Brief;
using Backstory.Memory;
using Backstory.Resolution;

namespace Backstory.Ui.Handlers;

/// <summary>`POST /api/brief` — what the pinned action copies.</summary>
/// <remarks>
/// Build Spec Section 7.3 pins `Fix with &lt;agent&gt;` to the viewport, and there is no
/// agent until Week 4. Section 6.5 already answers what happens then: the primary
/// action becomes Copy brief, and *"the product must remain useful with no agent
/// configured at all"*.
/// <para>
/// So this is not a placeholder for a button that does nothing. A developer can hand
/// the brief to any assistant themselves, which makes the product complete on its own
/// terms before agent integration exists.
/// </para>
/// </remarks>
public sealed class BriefHandler(UiState state)
{
    private readonly UiState _state = state;

    /// <param name="raw">The request body, or null when it exceeded the cap.</param>
    public HandlerResponse Compose(string? raw)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        if (raw is null)
        {
            return HandlerResponse.Error(413, "that is larger than Backstory will read in one go.");
        }

        string? text;

        try
        {
            using var document = JsonDocument.Parse(raw);
            var element = document.RootElement;

            text = element.TryGetProperty("text", out var given) ? given.GetString() : null;

            if (text is null && element.TryGetProperty("case_id", out var id) && id.TryGetInt64(out var caseId))
            {
                using var store = new CaseStore(_state.StorePath);
                text = store.History.FindCaseInput(root, caseId);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        return string.IsNullOrWhiteSpace(text)
            ? HandlerResponse.Error(400, "there was nothing to write a brief about.")
            : Write(root, text);
    }

    private HandlerResponse Write(string root, string text)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;

            var result = AnalysisPipeline.Run(new AnalysisOptions
            {
                ProjectRoot = root,
                Input = text,
                Now = now,
                IncludeGit = true,

                // Read history, write nothing. Composing a brief for an analysis the
                // developer is already looking at must not record a second case — but it
                // must still recall what fixed this error last time, because the brief is
                // where that reaches the agent (FR-034).
                IncludeMemory = true,
                RecordCase = false,
                StorePath = _state.StorePath,
            });

            var brief = BriefComposer.Compose(new BriefInput
            {
                Result = result,
                Now = now,
                PriorOccurrence = result.PriorOccurrence,
            });

            var body = new StringBuilder("{\"markdown\":").Append(JsonText.Escape(brief.Markdown))
                .Append(",\"estimated_tokens\":").Append(brief.EstimatedTokens)
                .Append(",\"budget\":").Append(brief.Budget)
                .Append(",\"within_budget\":").Append(brief.WithinBudget ? "true" : "false")
                .Append(",\"redaction_count\":").Append(brief.RedactionCount)
                .Append(",\"omitted\":[");

            for (var i = 0; i < brief.Reductions.Count; i++)
            {
                if (i > 0)
                {
                    body.Append(',');
                }

                body.Append(JsonText.Escape(brief.Reductions[i].Detail));
            }

            return HandlerResponse.Json(200, body.Append("]}").ToString());
        }
        catch (ProjectRootException ex)
        {
            return HandlerResponse.Error(400, ex.Message);
        }
    }
}
