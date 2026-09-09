using System.Text;
using System.Text.Json;
using Backstory.Agent;
using Backstory.Domain;
using Backstory.Memory;

namespace Backstory.Ui.Handlers;

/// <summary>`GET`, `POST` and `DELETE /api/agent` — which agent, or none.</summary>
/// <remarks>
/// <b>None is a supported state, not a degraded one.</b> AC-11 makes "fully usable with
/// no agent configured" a release criterion, so a null profile is answered by the
/// interface making the primary action Copy brief — never by a disabled control.
/// </remarks>
public sealed class AgentHandler(UiState state)
{
    private readonly UiState _state = state;

    /// <summary>The configured profile, and what was found on this machine.</summary>
    public HandlerResponse Read()
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        using var store = new CaseStore(_state.StorePath);
        var profile = store.Runs.ReadProfile(root);

        var body = new StringBuilder("{\"configured\":");

        if (profile is null)
        {
            body.Append("null");
        }
        else
        {
            body.Append(JsonSerializer.Serialize(profile, AnalysisJsonContext.Default.AgentProfile));
        }

        body.Append(",\"detected\":[");

        var detected = AgentDetector.Detect();

        for (var i = 0; i < detected.Count; i++)
        {
            if (i > 0)
            {
                body.Append(',');
            }

            body.Append("{\"label\":").Append(JsonText.Escape(detected[i].Label))
                .Append(",\"command\":").Append(JsonText.Escape(detected[i].Command))
                .Append(",\"stdin\":").Append(detected[i].Stdin ? "true" : "false")
                .Append(",\"args\":[");

            for (var a = 0; a < detected[i].Args.Count; a++)
            {
                if (a > 0)
                {
                    body.Append(',');
                }

                body.Append(JsonText.Escape(detected[i].Args[a]));
            }

            body.Append("]}");
        }

        return HandlerResponse.Json(200, body.Append("]}").ToString());
    }

    /// <summary>Stores a profile, or says exactly why it cannot be used.</summary>
    /// <remarks>
    /// Validated when it is saved, not when the developer is trying to fix a crash
    /// (FR-006). The failures below are the ones from
    /// `contracts/agent-profile.md`, in the words that contract fixes.
    /// </remarks>
    public HandlerResponse Save(string? raw)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        if (raw is null)
        {
            return HandlerResponse.Error(413, "that is larger than Backstory will read in one go.");
        }

        AgentProfile? profile;

        try
        {
            profile = JsonSerializer.Deserialize(raw, AnalysisJsonContext.Default.AgentProfile);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return HandlerResponse.Error(400, "that request was not readable.");
        }

        if (profile is null || string.IsNullOrWhiteSpace(profile.Label) || profile.Label.Length > 40)
        {
            return HandlerResponse.Error(400, "give it a name you will recognise.");
        }

        if (AgentDetector.Resolve(profile.Command) is null)
        {
            return HandlerResponse.Error(400, $"no program named {profile.Command} was found.");
        }

        var cwd = string.IsNullOrWhiteSpace(profile.Cwd) ? root : profile.Cwd;

        if (!cwd.Contains(AgentInvocationBuilder.ProjectRootPlaceholder, StringComparison.Ordinal)
            && !Directory.Exists(cwd))
        {
            return HandlerResponse.Error(400, "that working directory does not exist.");
        }

        var placeholders = profile.Args.Count(a =>
            a.Contains(AgentInvocationBuilder.BriefPlaceholder, StringComparison.Ordinal) ||
            a.Contains(AgentInvocationBuilder.BriefPathPlaceholder, StringComparison.Ordinal));

        if (placeholders > 1)
        {
            return HandlerResponse.Error(400, "use {brief} or {brief_path} once, not both.");
        }

        using var store = new CaseStore(_state.StorePath);

        // The clock is read here, at the delivery edge, and passed inward.
        return store.Runs.SaveProfile(root, profile, DateTimeOffset.UtcNow)
            ? HandlerResponse.Json(200, JsonSerializer.Serialize(profile, AnalysisJsonContext.Default.AgentProfile))
            : HandlerResponse.Error(500, "that could not be remembered.");
    }

    /// <summary>Removes the profile. The product returns to a supported way of working.</summary>
    public HandlerResponse Remove()
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        using var store = new CaseStore(_state.StorePath);
        store.Runs.SaveProfile(root, null, DateTimeOffset.UtcNow);

        return HandlerResponse.Empty(204);
    }
}
