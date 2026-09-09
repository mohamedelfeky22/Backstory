using Microsoft.Data.Sqlite;

namespace Backstory.Memory;

/// <summary>Creates the case-store schema.</summary>
/// <remarks>
/// Build Spec Section 10 as written, including the columns Week 2 does not populate.
/// Creating the table Week 4 needs costs almost nothing now and avoids a migration
/// against a store that will by then hold a developer's own history.
/// <para>
/// Section 10 requires the file be inspectable with any SQLite client, so the schema
/// stays plain: no triggers, no views, no extensions.
/// </para>
/// </remarks>
internal static class StoreSchema
{
    internal const int Version = 1;

    private const string Ddl = """
        CREATE TABLE IF NOT EXISTS projects (
            id                 INTEGER PRIMARY KEY,
            root_path          TEXT NOT NULL UNIQUE,
            name               TEXT,
            detected_language  TEXT,
            build_system       TEXT,
            git_remote         TEXT,
            agent_profile_json TEXT,
            created_at         TEXT NOT NULL,
            last_used_at       TEXT
        );

        CREATE TABLE IF NOT EXISTS cases (
            id            INTEGER PRIMARY KEY,
            project_id    INTEGER NOT NULL REFERENCES projects(id),
            kind          TEXT NOT NULL,
            signature     TEXT NOT NULL,
            error_type    TEXT,
            error_message TEXT,
            raw_input     TEXT,
            status        TEXT NOT NULL,
            created_at    TEXT NOT NULL,
            solved_at     TEXT
        );

        CREATE INDEX IF NOT EXISTS idx_cases_project_signature
            ON cases(project_id, signature);

        CREATE TABLE IF NOT EXISTS frames (
            id            INTEGER PRIMARY KEY,
            case_id       INTEGER NOT NULL REFERENCES cases(id),
            ordinal       INTEGER NOT NULL,
            raw           TEXT NOT NULL,
            symbol        TEXT,
            file          TEXT,
            line          INTEGER,
            is_user_code  INTEGER NOT NULL,
            resolved_path TEXT
        );

        CREATE INDEX IF NOT EXISTS idx_frames_case ON frames(case_id);

        CREATE TABLE IF NOT EXISTS evidence (
            id           INTEGER PRIMARY KEY,
            case_id      INTEGER NOT NULL REFERENCES cases(id),
            kind         TEXT NOT NULL,
            payload_json TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_evidence_case ON evidence(case_id);

        CREATE TABLE IF NOT EXISTS runs (
            id               INTEGER PRIMARY KEY,
            case_id          INTEGER NOT NULL REFERENCES cases(id),
            agent_label      TEXT,
            brief_text       TEXT NOT NULL,
            token_estimate   INTEGER NOT NULL,
            redaction_count  INTEGER NOT NULL,
            started_at       TEXT NOT NULL,
            ended_at         TEXT,
            outcome          TEXT,
            exit_code        INTEGER,
            output_text      TEXT,
            diff_text        TEXT,
            explanation_text TEXT
        );

        CREATE INDEX IF NOT EXISTS idx_runs_case ON runs(case_id);

        CREATE TABLE IF NOT EXISTS schema_meta (
            key   TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;

    internal static void Apply(SqliteConnection connection)
    {
        using (var command = connection.CreateCommand())
        {
            command.CommandText = Ddl;
            command.ExecuteNonQuery();
        }

        AddLastUsedAt(connection);
        AddRunOutcome(connection);

        using var version = connection.CreateCommand();
        version.CommandText = "INSERT OR IGNORE INTO schema_meta(key, value) VALUES ('version', $v);";
        version.Parameters.AddWithValue("$v", Version.ToString());
        version.ExecuteNonQuery();
    }

    /// <summary>
    /// Adds <c>projects.last_used_at</c> to a store created before Week 3.
    /// </summary>
    /// <remarks>
    /// The remark above is right that creating columns early avoids migrations, and this
    /// is the one it did not foresee. "When was this project last used" was derived from
    /// <c>MAX(cases.created_at)</c>, which cannot answer for a project a developer chose
    /// and has not yet pasted into — and FR-003 says choosing is enough to be remembered.
    /// <para>
    /// <c>CREATE TABLE IF NOT EXISTS</c> does nothing to a table that already exists, so a
    /// store on disk from Week 2 needs the column added rather than declared. Guarded by
    /// a lookup rather than by catching the duplicate-column error: a store this fails
    /// against is a developer's own history, and the failure should be a readable one.
    /// </para>
    /// <para>
    /// Old rows keep a null here and fall back to the derived value, so nothing already
    /// recorded loses its place in the list.
    /// </para>
    /// </remarks>
    private static void AddLastUsedAt(SqliteConnection connection)
    {
        using (var columns = connection.CreateCommand())
        {
            columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('projects') WHERE name = 'last_used_at';";

            if (Convert.ToInt64(columns.ExecuteScalar() ?? 0L) > 0)
            {
                return;
            }
        }

        using var add = connection.CreateCommand();
        add.CommandText = "ALTER TABLE projects ADD COLUMN last_used_at TEXT;";
        add.ExecuteNonQuery();
    }

    /// <summary>
    /// Adds <c>runs.outcome</c> to a store created before Week 4.
    /// </summary>
    /// <remarks>
    /// Week 2 wrote the <c>runs</c> table against this week's need and got most of it
    /// right. What it could not foresee is that a run has four endings and only one of
    /// them has an exit code: a command that never started, a run the developer stopped,
    /// and a run the host exited under all leave <c>exit_code</c> null, and the interface
    /// has to tell them apart (FR-022).
    /// <para>
    /// Encoding them as sentinel exit codes was the alternative. It would make the store
    /// lie to a developer reading it with a SQLite client — <c>-1</c> means something
    /// specific on their machine, and it would not be this.
    /// </para>
    /// <para>
    /// Same shape as <see cref="AddLastUsedAt"/>, for the same reason: a store on disk
    /// from an earlier week needs the column added rather than declared, and the failure
    /// should be readable because the file is a developer's own history.
    /// </para>
    /// </remarks>
    private static void AddRunOutcome(SqliteConnection connection)
    {
        using (var columns = connection.CreateCommand())
        {
            columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('runs') WHERE name = 'outcome';";

            if (Convert.ToInt64(columns.ExecuteScalar() ?? 0L) > 0)
            {
                return;
            }
        }

        using var add = connection.CreateCommand();
        add.CommandText = "ALTER TABLE runs ADD COLUMN outcome TEXT;";
        add.ExecuteNonQuery();
    }
}
