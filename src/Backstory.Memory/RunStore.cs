using System.Text.Json;
using Backstory.Domain;
using Microsoft.Data.Sqlite;

namespace Backstory.Memory;

/// <summary>What the store records about agents: which one, what was sent, how it ended.</summary>
/// <remarks>
/// Separated from <see cref="CaseStore"/> for the same reason <see cref="CaseHistory"/>
/// is: recording what an analysis found and recording what an agent did are different
/// responsibilities, and a file whose name you cannot state in one noun is doing too
/// much. This one is "the agent side of the store".
/// <para>
/// The connection is borrowed, not owned. <see cref="CaseStore"/> opens and closes it,
/// and a null one means the store is unavailable — which every method here answers with
/// a null or a false, because losing the record is never a reason to withhold the run
/// itself from the developer.
/// </para>
/// </remarks>
public sealed class RunStore
{
    private readonly SqliteConnection? _connection;

    internal RunStore(SqliteConnection? connection) => _connection = connection;

    /// <summary>
    /// Records a run at the moment the brief leaves the machine, and returns its id.
    /// </summary>
    /// <remarks>
    /// Written before the process starts rather than after it ends, because the row is
    /// the record of what was <i>sent</i> (FR-011, Principle VII). A run recorded only on
    /// completion would have nothing to show for an agent that never started, which is
    /// exactly the case a developer wants explained.
    /// </remarks>
    /// <returns>The run id, or null when the store is unavailable.</returns>
    public long? Start(
        long caseId,
        string? agentLabel,
        string briefText,
        int tokenEstimate,
        int redactionCount,
        DateTimeOffset at)
    {
        if (_connection is null)
        {
            return null;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO runs (case_id, agent_label, brief_text, token_estimate, redaction_count, started_at)
                VALUES ($case, $agent, $brief, $tokens, $redactions, $at)
                RETURNING id;
                """;
            command.Parameters.AddWithValue("$case", caseId);
            command.Parameters.AddWithValue("$agent", (object?)agentLabel ?? DBNull.Value);
            command.Parameters.AddWithValue("$brief", briefText);
            command.Parameters.AddWithValue("$tokens", tokenEstimate);
            command.Parameters.AddWithValue("$redactions", redactionCount);
            command.Parameters.AddWithValue("$at", StoredValue.Format(at));

            return command.ExecuteScalar() is long id ? id : null;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>Records how a run ended and what it left behind.</summary>
    /// <remarks>
    /// <paramref name="diffText"/> was read from the working tree, never composed:
    /// Backstory observes the agent's changes and authors none. The output is already
    /// bounded to 2 MB by the buffer that held it, so nothing larger than what was in
    /// memory reaches the store.
    /// </remarks>
    public void Complete(
        long runId,
        RunOutcome outcome,
        int? exitCode,
        string? outputText,
        string? diffText,
        string? explanationText,
        DateTimeOffset at)
    {
        if (_connection is null)
        {
            return;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                UPDATE runs
                   SET ended_at = $at,
                       outcome = $outcome,
                       exit_code = $exit,
                       output_text = $output,
                       diff_text = $diff,
                       explanation_text = $explanation
                 WHERE id = $id;
                """;
            command.Parameters.AddWithValue("$id", runId);
            command.Parameters.AddWithValue("$at", StoredValue.Format(at));
            command.Parameters.AddWithValue("$outcome", StoredValue.Wire(outcome));
            command.Parameters.AddWithValue("$exit", (object?)exitCode ?? DBNull.Value);
            command.Parameters.AddWithValue("$output", (object?)outputText ?? DBNull.Value);
            command.Parameters.AddWithValue("$diff", (object?)diffText ?? DBNull.Value);
            command.Parameters.AddWithValue("$explanation", (object?)explanationText ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            // The developer is looking at the result on screen. Failing to file it is
            // not a reason to take it away from them.
        }
    }

    /// <summary>Reads the agent profile configured for a project.</summary>
    /// <remarks>
    /// Null is a supported state, not a degraded one: AC-11 requires the product to be
    /// fully usable with no agent configured, and the interface answers a null profile by
    /// making the primary action Copy brief.
    /// </remarks>
    public AgentProfile? ReadProfile(string projectRoot)
    {
        if (_connection is null)
        {
            return null;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT agent_profile_json FROM projects WHERE root_path = $root;";
            command.Parameters.AddWithValue("$root", StoredValue.Normalise(projectRoot));

            return command.ExecuteScalar() is string json && json.Length > 0
                ? JsonSerializer.Deserialize(json, AnalysisJsonContext.Default.AgentProfile)
                : null;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException)
        {
            // A profile that cannot be read is one the developer must set again. It is
            // not a reason to refuse them the analysis they came for.
            return null;
        }
    }

    /// <summary>Stores the agent profile for a project, or clears it when null.</summary>
    /// <remarks>
    /// The project row is created if it is not already there. Without that, storing a
    /// profile silently depended on the developer having done something else first —
    /// chosen the project through the interface, or analysed something in it — and the
    /// failure was a 500 saying "that could not be remembered", which is true and useless.
    /// <para>
    /// A row created here carries a root and an instant and nothing else: what language it
    /// is, what it builds with and whether it is a Git working tree are things detection
    /// answers, and inventing them from an agent profile would put a guess in the store.
    /// </para>
    /// </remarks>
    public bool SaveProfile(string projectRoot, AgentProfile? profile, DateTimeOffset at)
    {
        if (_connection is null)
        {
            return false;
        }

        try
        {
            var root = StoredValue.Normalise(projectRoot);

            using (var ensure = _connection.CreateCommand())
            {
                ensure.CommandText = """
                    INSERT INTO projects (root_path, name, created_at, last_used_at)
                    VALUES ($root, $name, $at, $at)
                    ON CONFLICT(root_path) DO NOTHING;
                    """;
                ensure.Parameters.AddWithValue("$root", root);
                ensure.Parameters.AddWithValue("$name", Path.GetFileName(
                    projectRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
                ensure.Parameters.AddWithValue("$at", StoredValue.Format(at));
                ensure.ExecuteNonQuery();
            }

            using var command = _connection.CreateCommand();
            command.CommandText = "UPDATE projects SET agent_profile_json = $json WHERE root_path = $root;";
            command.Parameters.AddWithValue("$root", root);
            command.Parameters.AddWithValue("$json", profile is null
                ? DBNull.Value
                : JsonSerializer.Serialize(profile, AnalysisJsonContext.Default.AgentProfile));

            return command.ExecuteNonQuery() > 0;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException)
        {
            return false;
        }
    }
}
