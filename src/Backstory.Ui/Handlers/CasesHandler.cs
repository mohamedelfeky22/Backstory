using System.Globalization;
using System.Net;
using System.Text;
using Backstory.Memory;

namespace Backstory.Ui.Handlers;

/// <summary>`GET /api/cases` and `GET /api/cases/{id}`.</summary>
public sealed class CasesHandler(UiState state)
{
    private const int DefaultLimit = 10;
    private const int MaxLimit = 50;

    private readonly UiState _state = state;

    public void List(HttpListenerContext context)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            ResponseWriter.Json(context.Response, 200, "{\"cases\":[]}");
            return;
        }

        var limit = DefaultLimit;

        if (int.TryParse(context.Request.QueryString["limit"], NumberStyles.None,
                CultureInfo.InvariantCulture, out var requested))
        {
            limit = Math.Clamp(requested, 1, MaxLimit);
        }

        using var store = new CaseStore(_state.StorePath);

        var body = new StringBuilder("{\"cases\":[");
        var first = true;

        foreach (var summary in store.ListRecentCases(root, limit))
        {
            if (!first)
            {
                body.Append(',');
            }

            first = false;

            body.Append("{\"id\":").Append(summary.Id)
                .Append(",\"kind\":").Append(JsonText.Escape(summary.Kind))
                .Append(",\"error_type\":").Append(JsonText.Escape(summary.ErrorType))
                .Append(",\"error_message\":").Append(JsonText.Escape(summary.ErrorMessage))
                .Append(",\"status\":").Append(JsonText.Escape(summary.Status.ToString().ToLowerInvariant()))
                .Append(",\"created_at\":").Append(JsonText.Escape(
                    summary.CreatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)))
                .Append(",\"occurrence_count\":").Append(summary.OccurrenceCount)
                .Append('}');
        }

        ResponseWriter.Json(context.Response, 200, body.Append("]}").ToString());
    }

    /// <summary>
    /// Reopens one case by analysing its captured text again.
    /// </summary>
    /// <remarks>
    /// Re-analysed rather than replayed, deliberately. The code has moved on since the
    /// case was filed — that is usually the whole reason a developer is looking at it
    /// again — and rendering week-old evidence as though it were current would be a
    /// claim the product cannot support. It also keeps one rendering path rather than
    /// two.
    /// <para>
    /// A case belonging to another project is a 404 rather than a 403, so the caller
    /// learns nothing about what exists elsewhere.
    /// </para>
    /// </remarks>
    public void One(HttpListenerContext context)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            ResponseWriter.Error(context.Response, 400, "choose a project first.");
            return;
        }

        var path = context.Request.Url?.AbsolutePath ?? string.Empty;
        var tail = path["/api/cases/".Length..];

        if (!long.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out var caseId))
        {
            ResponseWriter.Error(context.Response, 404, "no such case.");
            return;
        }

        using var store = new CaseStore(_state.StorePath);
        var input = store.FindCaseInput(root, caseId);

        if (input is null)
        {
            ResponseWriter.Error(context.Response, 404, "no such case.");
            return;
        }

        _state.Analyze.Analyse(context, root, input);
    }
}
