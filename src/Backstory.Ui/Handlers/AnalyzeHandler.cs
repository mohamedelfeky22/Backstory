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

    /// <param name="body">The request body, or null when it exceeded the cap.</param>
    public HandlerResponse Run(string? body)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project before analysing anything.");
        }

        if (body is null)
        {
            return HandlerResponse.Error(413, "that is larger than Backstory will read in one go.");
        }

        string? text;

        try
        {
            using var document = JsonDocument.Parse(body);
            text = document.RootElement.TryGetProperty("text", out var value) ? value.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        return string.IsNullOrWhiteSpace(text)
            ? HandlerResponse.Error(400, "there was nothing to analyse.")
            : Analyse(root, text);
    }

    /// <summary>Runs the analysis and serialises the document.</summary>
    /// <remarks>
    /// The clock is read here, once, and passed inward as an input — the same rule the
    /// CLI follows, for the same reason. Once per request rather than once per host:
    /// a host that read it at startup would report every recency as of launch, so
    /// "changed 6 minutes ago" would mean six minutes before the window opened.
    /// </remarks>
    internal HandlerResponse Analyse(string root, string text)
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

            return HandlerResponse.Json(200, Serialise(result));
        }
        catch (ProjectRootException ex)
        {
            return HandlerResponse.Error(400, ex.Message);
        }
    }

    /// <summary>The document, exactly as `backstory --json` prints it.</summary>
    internal static byte[] Serialise(AnalysisResult result) =>
        JsonSerializer.SerializeToUtf8Bytes(result, AnalysisJsonContext.Default.AnalysisResult);
}
