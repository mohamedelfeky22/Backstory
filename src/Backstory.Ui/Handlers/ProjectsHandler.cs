using System.Text;
using System.Text.Json;
using Backstory.Memory;
using Backstory.Resolution;

namespace Backstory.Ui.Handlers;

/// <summary>`GET /api/projects` and `POST /api/projects`.</summary>
/// <remarks>
/// The one-line confirmation of FR-002, in structured form: what language, what build
/// system, and whether Git has anything to say. A developer who chose the wrong folder
/// finds out here rather than after pasting a trace that resolves nothing.
/// </remarks>
public sealed class ProjectsHandler(UiState state)
{
    private readonly UiState _state = state;

    public HandlerResponse List()
    {
        using var store = new CaseStore(_state.StorePath);

        var body = new StringBuilder("{\"current\":")
            .Append(JsonText.Escape(_state.CurrentProjectRoot))
            .Append(",\"projects\":[");

        var first = true;

        foreach (var project in store.History.ListProjects())
        {
            if (!first)
            {
                body.Append(',');
            }

            first = false;
            Append(body, project);
        }

        return HandlerResponse.Json(200, body.Append("]}").ToString());
    }

    /// <param name="raw">The request body, or null when it exceeded the cap.</param>
    public HandlerResponse Choose(string? raw)
    {
        if (raw is null)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        string? root;

        try
        {
            using var document = JsonDocument.Parse(raw);
            root = document.RootElement.TryGetProperty("root", out var value) ? value.GetString() : null;
        }
        catch (JsonException)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            return HandlerResponse.Error(400, "no folder was given.");
        }

        try
        {
            // Detection is the thing that can fail, and it fails with a sentence.
            var project = ProjectDetector.Detect(root);

            _state.CurrentProjectRoot = project.Root;

            var body = new StringBuilder();
            Append(body, project.Root, Path.GetFileName(project.Root.TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                project.DetectedLanguage?.ToString(), project.BuildSystem?.ToString(),
                project.IsGitWorkingTree, null);

            return HandlerResponse.Json(200, body.ToString());
        }
        catch (ProjectRootException ex)
        {
            // FR-005: say why, on the same screen, and let another folder be chosen.
            return HandlerResponse.Error(400, ex.Message);
        }
    }

    private static void Append(StringBuilder body, ProjectSummary project) =>
        Append(body, project.Root, project.Name, project.DetectedLanguage, project.BuildSystem,
            null, project.LastUsedAt);

    private static void Append(
        StringBuilder body,
        string root,
        string name,
        string? language,
        string? buildSystem,
        bool? isGitWorkingTree,
        DateTimeOffset? lastUsedAt)
    {
        body.Append("{\"root\":").Append(JsonText.Escape(root))
            .Append(",\"name\":").Append(JsonText.Escape(name))
            .Append(",\"detected_language\":").Append(JsonText.Escape(language))
            .Append(",\"build_system\":").Append(JsonText.Escape(buildSystem));

        if (isGitWorkingTree is { } git)
        {
            body.Append(",\"is_git_working_tree\":").Append(git ? "true" : "false");
        }

        if (lastUsedAt is { } used)
        {
            body.Append(",\"last_used_at\":").Append(JsonText.Escape(
                used.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)));
        }

        body.Append('}');
    }
}
