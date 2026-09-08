using System.Net;
using System.Text;
using System.Text.Json;
using Backstory.Analysis;
using Backstory.Domain;
using Backstory.Resolution;

namespace Backstory.Ui.Handlers;

/// <summary>`POST /api/analyze` — the centre of the feature.</summary>
/// <remarks>
/// Runs the pipeline the CLI runs and returns the document the CLI prints. Not a
/// browser-shaped variant of it: there is one description of an analysis, it has a
/// published schema, and a test evaluates real output against that schema. A second
/// shape would be a second thing to keep in step, and the first time they diverged the
/// schema test would still pass while the screen showed something else.
/// <para>
/// It also means a developer can check the screen against `backstory --json` and get
/// the same bytes, which is the same falsifiability argument Principle VII makes about
/// the analysis itself.
/// </para>
/// </remarks>
public sealed class AnalyzeHandler(UiState state)
{
    private readonly UiState _state = state;

    public void Run(HttpListenerContext context)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            ResponseWriter.Error(context.Response, 400, "choose a project before analysing anything.");
            return;
        }

        var body = RequestBody.Read(context.Request);

        if (body is null)
        {
            ResponseWriter.Error(context.Response, 413, "that is larger than Backstory will read in one go.");
            return;
        }

        string? text;

        try
        {
            using var document = JsonDocument.Parse(body);
            text = document.RootElement.TryGetProperty("text", out var value) ? value.GetString() : null;
        }
        catch (JsonException)
        {
            ResponseWriter.Error(context.Response, 400, "that request was not readable.");
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            ResponseWriter.Error(context.Response, 400, "there was nothing to analyse.");
            return;
        }

        Analyse(context, root, text);
    }

    /// <summary>Runs the analysis and writes the document.</summary>
    /// <remarks>
    /// The clock is read here, once, and passed inward as an input — the same rule the
    /// CLI follows, for the same reason. Once per request rather than once per host:
    /// a host that read it at startup would report every recency as of launch, so
    /// "changed 6 minutes ago" would mean six minutes before the window opened.
    /// </remarks>
    internal void Analyse(HttpListenerContext context, string root, string text)
    {
        try
        {
            var result = AnalysisPipeline.Run(new AnalysisOptions
            {
                ProjectRoot = root,
                Input = text,
                Now = DateTimeOffset.UtcNow,
                IncludeGit = true,
                IncludeMemory = true,
                StorePath = _state.StorePath,
            });

            var json = JsonSerializer.SerializeToUtf8Bytes(result, AnalysisJsonContext.Default.AnalysisResult);
            ResponseWriter.Json(context.Response, 200, json);
        }
        catch (ProjectRootException ex)
        {
            ResponseWriter.Error(context.Response, 400, ex.Message);
        }
    }

    /// <summary>Shared by this handler and the one that reopens a stored case.</summary>
    internal static byte[] Serialise(AnalysisResult result) =>
        JsonSerializer.SerializeToUtf8Bytes(result, AnalysisJsonContext.Default.AnalysisResult);

    internal static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}
