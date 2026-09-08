using System.Net;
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

    public void Compose(HttpListenerContext context)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            ResponseWriter.Error(context.Response, 400, "choose a project first.");
            return;
        }

        var raw = RequestBody.Read(context.Request);

        if (raw is null)
        {
            ResponseWriter.Error(context.Response, 413, "that is larger than Backstory will read in one go.");
            return;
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
                text = store.FindCaseInput(root, caseId);
            }
        }
        catch (JsonException)
        {
            ResponseWriter.Error(context.Response, 400, "that request was not readable.");
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            ResponseWriter.Error(context.Response, 400, "there was nothing to write a brief about.");
            return;
        }

        Write(context, root, text);
    }

    private void Write(HttpListenerContext context, string root, string text)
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

                // The brief is composed from an analysis the developer is already
                // looking at. Recording a second case for the same paste would inflate
                // the occurrence count for pressing a button.
                IncludeMemory = false,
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

            ResponseWriter.Json(context.Response, 200, body.Append("]}").ToString());
        }
        catch (ProjectRootException ex)
        {
            ResponseWriter.Error(context.Response, 400, ex.Message);
        }
    }
}
