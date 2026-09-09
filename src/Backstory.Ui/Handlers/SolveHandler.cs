using Backstory.Memory;

namespace Backstory.Ui.Handlers;

/// <summary>`POST /api/cases/{id}/solved` — the developer's own verdict.</summary>
/// <remarks>
/// A person marks a case solved; Backstory never decides it did. An agent that exited zero
/// has exited zero, which is not the same as the failure being fixed — and the difference
/// is exactly the kind of claim Principle I keeps this product out of.
/// <para>
/// It is what makes case memory worth anything: AC-12 asks that a re-pasted error surface
/// what fixed it last time, and "last time" means a run somebody was willing to call
/// solved.
/// </para>
/// </remarks>
public sealed class SolveHandler(UiState state)
{
    private readonly UiState _state = state;

    public HandlerResponse Solve(string path)
    {
        if (_state.CurrentProjectRoot is not { } root)
        {
            return HandlerResponse.Error(400, "choose a project first.");
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // api / cases / {id} / solved
        if (segments.Length < 3 || !long.TryParse(segments[2], out var caseId))
        {
            return HandlerResponse.Error(404, "no such case.");
        }

        // The clock is read here, at the edge, and passed inward.
        var now = DateTimeOffset.UtcNow;

        using var store = new CaseStore(_state.StorePath);

        // Scoped to the project, so a case id from another codebase is simply absent —
        // the same rule every other query here follows. Marking one already solved is not
        // an error: the developer said the same thing twice.
        return store.MarkSolved(root, caseId, now)
            ? HandlerResponse.Json(200, $"{{\"case_id\":{caseId},\"status\":\"solved\"}}")
            : HandlerResponse.Error(404, "no such case in this project.");
    }
}
