using Microsoft.Data.Sqlite;

namespace Backstory.Memory;

/// <summary>The store read for a person rather than for the analysis.</summary>
/// <remarks>
/// <see cref="CaseStore"/> records what happened and answers the one question the
/// pipeline asks of history — has this signature been seen here before. These are the
/// other questions: what projects are there, what happened lately, and what text was
/// pasted. They exist because Week 3 put a screen in front of the store, and they are
/// separated from it because listing things for display is not the same responsibility
/// as recording them.
/// <para>
/// Every query is scoped to one project, for the same reason <see cref="CaseStore.FindPrior"/>
/// is: a list mixing in somebody else's codebase would be worse than no list. The
/// exception is <see cref="ListProjects"/>, whose whole job is to name them.
/// </para>
/// <para>
/// The connection is borrowed, not owned. <see cref="CaseStore"/> opens and closes it,
/// and a null one means the store is unavailable — which every method here answers with
/// an empty result, because losing history is not a reason to withhold an analysis.
/// </para>
/// </remarks>
public sealed class CaseHistory
{
    private readonly SqliteConnection? _connection;

    internal CaseHistory(SqliteConnection? connection) => _connection = connection;

    /// <summary>
    /// The projects this developer has analysed something in, most recent first.
    /// </summary>
    /// <remarks>
    /// Ordered by <c>last_used_at</c>, falling back to the newest case in the project.
    /// <para>
    /// This used to be derived from the newest case alone, on the reasoning that "when
    /// you last used this project" and "when you last analysed something in it" were the
    /// same fact — the store only ever heard about a project because an error happened
    /// in it. FR-003 is what made that false: choosing a project is using it, and a
    /// developer who picks a folder and closes the window before pasting had been
    /// forgotten. The column is now written on both, and the fallback is what keeps a
    /// store from Week 2, whose rows carry no timestamp of their own, in the order it
    /// already had.
    /// </para>
    /// <para>
    /// Note that `root_path` is stored normalised, which on Windows means lowercased,
    /// so the path is for matching rather than for display. `name` keeps its original
    /// case and is what a developer should see.
    /// </para>
    /// </remarks>
    public IReadOnlyList<ProjectSummary> ListProjects()
    {
        if (_connection is null)
        {
            return [];
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT p.root_path, p.name, p.detected_language, p.build_system,
                       COALESCE(p.last_used_at, MAX(c.created_at)) AS last_used
                FROM projects p
                LEFT JOIN cases c ON c.project_id = p.id
                GROUP BY p.id
                ORDER BY last_used DESC NULLS LAST, p.created_at DESC
                """;

            var projects = new List<ProjectSummary>();
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                projects.Add(new ProjectSummary
                {
                    Root = reader.GetString(0),
                    Name = reader.IsDBNull(1) ? reader.GetString(0) : reader.GetString(1),
                    DetectedLanguage = reader.IsDBNull(2) ? null : reader.GetString(2),
                    BuildSystem = reader.IsDBNull(3) ? null : reader.GetString(3),
                    LastUsedAt = reader.IsDBNull(4) ? null : StoredValue.ParseInstant(reader.GetString(4)),
                });
            }

            return projects;
        }
        catch (SqliteException)
        {
            return [];
        }
    }

    /// <summary>The most recent cases for one project, newest first.</summary>
    /// <remarks>
    /// Scoped to the project for the same reason <see cref="FindPrior"/> is: a list
    /// mixing in somebody else's codebase would be worse than no list.
    /// <para>
    /// One row per distinct error, not per occurrence. The store keeps every occurrence
    /// — that is what makes <c>occurrence_count</c> and "seen here before" possible —
    /// but a developer chasing one recurring failure would otherwise open the input
    /// screen to the same error eight times, which is a list that pushes everything
    /// else off the screen precisely when the other errors matter most. The latest
    /// occurrence stands for the group, and carries the count of the rest.
    /// </para>
    /// </remarks>
    public IReadOnlyList<CaseSummary> ListRecentCases(string projectRoot, int limit)
    {
        if (_connection is null)
        {
            return [];
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT c.id, c.kind, c.error_type, c.error_message, c.status, c.created_at,
                       (SELECT COUNT(*) FROM cases s
                        WHERE s.project_id = c.project_id AND s.signature = c.signature)
                FROM cases c
                JOIN projects p ON p.id = c.project_id
                WHERE p.root_path = $root
                  AND c.id = (SELECT latest.id FROM cases latest
                              WHERE latest.project_id = c.project_id
                                AND latest.signature = c.signature
                              ORDER BY latest.created_at DESC, latest.id DESC
                              LIMIT 1)
                ORDER BY c.created_at DESC, c.id DESC
                LIMIT $limit
                """;
            command.Parameters.AddWithValue("$root", StoredValue.Normalise(projectRoot));
            command.Parameters.AddWithValue("$limit", limit);

            var cases = new List<CaseSummary>();
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                cases.Add(new CaseSummary
                {
                    Id = reader.GetInt64(0),
                    Kind = reader.GetString(1),
                    ErrorType = reader.IsDBNull(2) ? null : reader.GetString(2),
                    ErrorMessage = reader.IsDBNull(3) ? null : reader.GetString(3),
                    Status = StoredValue.ParseStatus(reader.GetString(4)),
                    CreatedAt = StoredValue.ParseInstant(reader.GetString(5)),
                    OccurrenceCount = reader.GetInt32(6),
                });
            }

            return cases;
        }
        catch (SqliteException)
        {
            return [];
        }
    }

    /// <summary>
    /// The captured text of one case, so it can be analysed again.
    /// </summary>
    /// <remarks>
    /// Scoped to the project, which is what makes a case from another project simply
    /// absent rather than forbidden — the caller learns nothing about what exists
    /// elsewhere.
    /// </remarks>
    public string? FindCaseInput(string projectRoot, long caseId)
    {
        if (_connection is null)
        {
            return null;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT c.raw_input
                FROM cases c
                JOIN projects p ON p.id = c.project_id
                WHERE p.root_path = $root AND c.id = $id
                """;
            command.Parameters.AddWithValue("$root", StoredValue.Normalise(projectRoot));
            command.Parameters.AddWithValue("$id", caseId);

            return command.ExecuteScalar() as string;
        }
        catch (SqliteException)
        {
            return null;
        }
    }
}
