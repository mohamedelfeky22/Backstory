using System.Globalization;
using System.Text.Json;
using Backstory.Domain;
using Microsoft.Data.Sqlite;

namespace Backstory.Memory;


/// <summary>The SQLite case store.</summary>
/// <remarks>
/// One file in the user's configuration directory, holding the Build Spec Section 10
/// model. The <c>projects</c> table carries a root path, which is what settles the
/// apparent contradiction in the spec between Section 1.3 and Sections 10 and 11: one
/// store spans several projects, and signature lookups are scoped to one.
/// <para>
/// <b>Every failure degrades rather than throws.</b> A developer runs this while
/// something is already broken; a locked database is not a reason to withhold the
/// analysis they came for. Losing case memory costs a nice-to-have, and saying so
/// costs a line.
/// </para>
/// </remarks>
public sealed class CaseStore : IDisposable
{
    private readonly SqliteConnection? _connection;

    /// <summary>Why the store is unavailable, or null when it is working.</summary>
    public string? Unavailable { get; }

    public bool IsAvailable => _connection is not null;

    /// <summary>The same store, read for a person: projects, recent cases, pasted text.</summary>
    public CaseHistory History { get; }

    /// <summary>Opens, or records why it could not be opened.</summary>
    public CaseStore(string databasePath)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,

                // Pooling holds the database file open past Dispose. For a tool that
                // runs for one command and exits, a pooled handle outliving its owner
                // means a lock left on a user's file - which the AOT spike found by
                // failing to delete its own temp database.
                Pooling = false,
            };

            _connection = new SqliteConnection(builder.ToString());
            _connection.Open();

            Execute("PRAGMA journal_mode = WAL;");
            Execute("PRAGMA foreign_keys = ON;");
            Execute("PRAGMA busy_timeout = 3000;");

            StoreSchema.Apply(_connection);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            _connection?.Dispose();
            _connection = null;
            Unavailable = ex.Message;
        }
        catch (Exception ex) when (ex is TypeInitializationException or DllNotFoundException or BadImageFormatException)
        {
            // SQLite is a native library, and under Native AOT it is a file beside the
            // executable rather than something the runtime carries. A developer who
            // copied backstory.exe on its own — which the documentation invited, by
            // calling this one binary — lands here.
            //
            // Losing history is not a reason to withhold an analysis: the frames, the
            // source, the Git evidence and the ranking are all computed without the
            // store, and the pipeline already reports MemoryUnavailable to whoever asked.
            // Before this catch existed the exception escaped the constructor and the
            // product that exists to read stack traces printed one of its own, with an
            // exit code of 127 and nothing analysed.
            _connection?.Dispose();
            _connection = null;

            Unavailable = "the SQLite library could not be loaded, so nothing was "
                + "remembered from this run. Keep e_sqlite3.dll beside backstory.exe.";
        }

        History = new CaseHistory(_connection);
    }

    /// <summary>The default store location: one file per user, spanning projects.</summary>
    public static string DefaultPath()
    {
        var configRoot = Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolderOption.Create);

        if (string.IsNullOrEmpty(configRoot))
        {
            configRoot = Path.Combine(Path.GetTempPath(), "backstory");
        }

        return Path.Combine(configRoot, "backstory", "cases.db");
    }

    /// <summary>
    /// Looks up an earlier occurrence of this signature in this project.
    /// </summary>
    /// <remarks>
    /// Scoped to the project (FR-019). A recall from somebody else's codebase would be
    /// worse than no recall at all.
    /// </remarks>
    public PriorOccurrence? FindPrior(string projectRoot, ErrorSignature signature)
    {
        if (_connection is null)
        {
            return null;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT c.id, MIN(c.created_at), MAX(c.created_at), COUNT(*),
                       (SELECT status FROM cases s
                        WHERE s.project_id = c.project_id AND s.signature = c.signature
                        ORDER BY CASE s.status WHEN 'solved' THEN 0 ELSE 1 END, s.created_at DESC
                        LIMIT 1)
                FROM cases c
                JOIN projects p ON p.id = c.project_id
                WHERE p.root_path = $root AND c.signature = $signature
                GROUP BY c.project_id, c.signature
                """;
            command.Parameters.AddWithValue("$root", StoredValue.Normalise(projectRoot));
            command.Parameters.AddWithValue("$signature", signature.Value);

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new PriorOccurrence
            {
                CaseId = reader.GetInt64(0),
                FirstSeenAt = StoredValue.ParseInstant(reader.GetString(1)),
                LastSeenAt = StoredValue.ParseInstant(reader.GetString(2)),
                OccurrenceCount = reader.GetInt32(3),
                Status = StoredValue.ParseStatus(reader.IsDBNull(4) ? "new" : reader.GetString(4)),
            };
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>Records a case, returning its identifier.</summary>
    public long? Record(CaseRecord record)
    {
        if (_connection is null)
        {
            return null;
        }

        try
        {
            using var transaction = _connection.BeginTransaction();
            var projectId = UpsertProject(record, transaction);

            using var command = _connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO cases (project_id, kind, signature, error_type, error_message,
                                   raw_input, status, created_at)
                VALUES ($project, $kind, $signature, $type, $message, $raw, 'analysed', $at);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$project", projectId);
            command.Parameters.AddWithValue("$kind", record.Kind.ToString().ToLowerInvariant());
            command.Parameters.AddWithValue("$signature", record.Signature.Value);
            command.Parameters.AddWithValue("$type", (object?)record.ErrorType ?? DBNull.Value);
            command.Parameters.AddWithValue("$message", (object?)record.ErrorMessage ?? DBNull.Value);
            command.Parameters.AddWithValue("$raw", (object?)record.RawInput ?? DBNull.Value);
            command.Parameters.AddWithValue("$at", StoredValue.Format(record.At));

            var id = (long)(command.ExecuteScalar() ?? 0L);
            transaction.Commit();
            return id;
        }
        catch (SqliteException)
        {
            // The analysis is already done and on its way to the developer. Failing to
            // remember it is not a reason to withhold it.
            return null;
        }
    }

    /// <summary>
    /// Remembers a project the developer chose, before anything has been analysed in it.
    /// </summary>
    /// <remarks>
    /// FR-003 says the chosen project is remembered and reopened, and choosing is the
    /// moment that becomes true — not the first paste. Without this a developer who picks
    /// a folder, reads the detection line and closes the window is asked for a folder
    /// again next time, having already answered.
    /// <para>
    /// It writes the project row and nothing else. No case, no counter, no history: the
    /// developer has not shown Backstory an error yet, and inventing one to record the
    /// choice would inflate every count the store is later asked about.
    /// </para>
    /// </remarks>
    /// <returns>False when the store is unavailable, which the caller may ignore.</returns>
    public bool RememberProject(ProjectInfo project, DateTimeOffset at)
    {
        if (_connection is null)
        {
            return false;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO projects (root_path, name, detected_language, build_system, created_at, last_used_at)
                VALUES ($root, $name, $language, $build, $at, $at)
                ON CONFLICT(root_path) DO UPDATE SET
                    detected_language = excluded.detected_language,
                    build_system = excluded.build_system,
                    last_used_at = excluded.last_used_at;
                """;

            command.Parameters.AddWithValue("$root", StoredValue.Normalise(project.Root));
            command.Parameters.AddWithValue("$name", Path.GetFileName(project.Root.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            command.Parameters.AddWithValue("$language", (object?)project.DetectedLanguage?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("$build", (object?)project.BuildSystem?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("$at", StoredValue.Format(at));

            command.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException)
        {
            // A store that cannot be written is not a reason to refuse the project the
            // developer just chose. They lose the reopen, not the session.
            return false;
        }
    }

    /// <summary>
    /// Attaches the frames, evidence and suspects to a recorded case.
    /// </summary>
    /// <remarks>
    /// Build Spec Section 10 keeps these in three tables, and without them the store
    /// records that an error happened and nothing about what was found — which makes
    /// it a counter rather than a memory. Week 4 reads them back to show a developer
    /// what the agent was told last time.
    /// <para>
    /// Everything written here has already been redacted by the pipeline. The store
    /// persists and outlives the run, so an unmasked secret written into it would sit
    /// in a developer's home directory indefinitely.
    /// </para>
    /// </remarks>
    public void RecordEvidence(long caseId, AnalysisResult result)
    {
        if (_connection is null)
        {
            return;
        }

        try
        {
            using var transaction = _connection.BeginTransaction();

            InsertFrames(caseId, result.Frames, transaction);

            InsertEvidence(caseId, "code_window",
                JsonSerializer.Serialize(result.Windows, AnalysisJsonContext.Default.IReadOnlyListCodeWindow), transaction);

            if (result.GitEvidence.Count > 0)
            {
                InsertEvidence(caseId, "git_blame",
                    JsonSerializer.Serialize(result.GitEvidence, AnalysisJsonContext.Default.IReadOnlyListGitEvidence), transaction);
            }

            if (result.Suspects.Count > 0)
            {
                InsertEvidence(caseId, "suspects",
                    JsonSerializer.Serialize(result.Suspects, AnalysisJsonContext.Default.IReadOnlyListSuspect), transaction);
            }

            transaction.Commit();
        }
        catch (Exception ex) when (ex is SqliteException or JsonException)
        {
            // The analysis is already on its way to the developer. Failing to file the
            // detail is not a reason to withhold it.
        }
    }

    /// <summary>Records the brief that was produced for a case.</summary>
    /// <remarks>
    /// The agent columns stay null until Week 4 supplies a run's output, diff and
    /// explanation. The row exists now so that arriving is an update rather than a
    /// migration against a store holding real history.
    /// </remarks>
    public void RecordRun(long caseId, string briefText, int tokenEstimate, int redactionCount, DateTimeOffset at)
    {
        if (_connection is null)
        {
            return;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO runs (case_id, brief_text, token_estimate, redaction_count, started_at)
                VALUES ($case, $brief, $tokens, $redactions, $at);
                """;
            command.Parameters.AddWithValue("$case", caseId);
            command.Parameters.AddWithValue("$brief", briefText);
            command.Parameters.AddWithValue("$tokens", tokenEstimate);
            command.Parameters.AddWithValue("$redactions", redactionCount);
            command.Parameters.AddWithValue("$at", StoredValue.Format(at));
            command.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
        }
    }

    private void InsertFrames(long caseId, IReadOnlyList<Frame> frames, SqliteTransaction transaction)
    {
        foreach (var frame in frames)
        {
            using var command = _connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO frames (case_id, ordinal, raw, symbol, file, line, is_user_code, resolved_path)
                VALUES ($case, $ordinal, $raw, $symbol, $file, $line, $user, $resolved);
                """;
            command.Parameters.AddWithValue("$case", caseId);
            command.Parameters.AddWithValue("$ordinal", frame.Ordinal);
            command.Parameters.AddWithValue("$raw", frame.Raw);
            command.Parameters.AddWithValue("$symbol", (object?)frame.Symbol ?? DBNull.Value);
            command.Parameters.AddWithValue("$file", (object?)frame.FileRef ?? DBNull.Value);
            command.Parameters.AddWithValue("$line", (object?)frame.Line ?? DBNull.Value);
            command.Parameters.AddWithValue("$user", frame.IsUserCode ? 1 : 0);
            command.Parameters.AddWithValue("$resolved", (object?)frame.ResolvedPath ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
    }

    private void InsertEvidence(long caseId, string kind, string payload, SqliteTransaction transaction)
    {
        using var command = _connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO evidence (case_id, kind, payload_json) VALUES ($case, $kind, $payload);";
        command.Parameters.AddWithValue("$case", caseId);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$payload", payload);
        command.ExecuteNonQuery();
    }

    /// <summary>Marks every case with this signature in this project as solved.</summary>
    public int MarkSolved(string projectRoot, ErrorSignature signature, DateTimeOffset at)
    {
        if (_connection is null)
        {
            return 0;
        }

        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                UPDATE cases SET status = 'solved', solved_at = $at
                WHERE signature = $signature
                  AND project_id = (SELECT id FROM projects WHERE root_path = $root)
                """;
            command.Parameters.AddWithValue("$at", StoredValue.Format(at));
            command.Parameters.AddWithValue("$signature", signature.Value);
            command.Parameters.AddWithValue("$root", StoredValue.Normalise(projectRoot));

            return command.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            return 0;
        }
    }


    public void Dispose()
    {
        _connection?.Close();
        _connection?.Dispose();
    }

    private long UpsertProject(CaseRecord record, SqliteTransaction transaction)
    {
        using var command = _connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO projects (root_path, name, detected_language, build_system, created_at, last_used_at)
            VALUES ($root, $name, $language, $build, $at, $at)
            ON CONFLICT(root_path) DO UPDATE SET
                detected_language = excluded.detected_language,
                build_system = excluded.build_system,
                last_used_at = excluded.last_used_at;
            SELECT id FROM projects WHERE root_path = $root;
            """;
        command.Parameters.AddWithValue("$root", StoredValue.Normalise(record.ProjectRoot));
        command.Parameters.AddWithValue("$name", Path.GetFileName(record.ProjectRoot.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        command.Parameters.AddWithValue("$language", (object?)record.DetectedLanguage ?? DBNull.Value);
        command.Parameters.AddWithValue("$build", (object?)record.BuildSystem ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", StoredValue.Format(record.At));

        return (long)(command.ExecuteScalar() ?? 0L);
    }

    private void Execute(string sql)
    {
        using var command = _connection!.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
