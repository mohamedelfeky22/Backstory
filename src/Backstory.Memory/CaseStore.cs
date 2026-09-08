using System.Globalization;
using System.Text.Json;
using Backstory.Domain;
using Microsoft.Data.Sqlite;

namespace Backstory.Memory;

/// <summary>What a case looks like on its way into the store.</summary>
public sealed record CaseRecord
{
    public required string ProjectRoot { get; init; }

    public required ErrorSignature Signature { get; init; }

    public required CaptureKind Kind { get; init; }

    public string? ErrorType { get; init; }

    /// <summary>Redacted before it reaches this record.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Redacted before it reaches this record.</summary>
    public string? RawInput { get; init; }

    public string? DetectedLanguage { get; init; }

    public string? BuildSystem { get; init; }

    /// <summary>The instant of the analysis. An input, never a clock read.</summary>
    public required DateTimeOffset At { get; init; }
}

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
            command.Parameters.AddWithValue("$root", Normalise(projectRoot));
            command.Parameters.AddWithValue("$signature", signature.Value);

            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new PriorOccurrence
            {
                CaseId = reader.GetInt64(0),
                FirstSeenAt = ParseInstant(reader.GetString(1)),
                LastSeenAt = ParseInstant(reader.GetString(2)),
                OccurrenceCount = reader.GetInt32(3),
                Status = ParseStatus(reader.IsDBNull(4) ? "new" : reader.GetString(4)),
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
            command.Parameters.AddWithValue("$at", Format(record.At));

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
            command.Parameters.AddWithValue("$at", Format(at));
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
            command.Parameters.AddWithValue("$at", Format(at));
            command.Parameters.AddWithValue("$signature", signature.Value);
            command.Parameters.AddWithValue("$root", Normalise(projectRoot));

            return command.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            return 0;
        }
    }

    /// <summary>
    /// The projects this developer has analysed something in, most recent first.
    /// </summary>
    /// <remarks>
    /// Ordered by the newest case in each project rather than by a `last_used_at`
    /// column, because there is no such column and adding one would be a migration
    /// against a store already holding real history. "When you last used this project"
    /// and "when you last analysed something in it" are the same fact here — the store
    /// only ever hears about a project because an error happened in it.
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
                       MAX(c.created_at) AS last_used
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
                    LastUsedAt = reader.IsDBNull(4) ? null : ParseInstant(reader.GetString(4)),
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
                ORDER BY c.created_at DESC, c.id DESC
                LIMIT $limit
                """;
            command.Parameters.AddWithValue("$root", Normalise(projectRoot));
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
                    Status = ParseStatus(reader.GetString(4)),
                    CreatedAt = ParseInstant(reader.GetString(5)),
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
            command.Parameters.AddWithValue("$root", Normalise(projectRoot));
            command.Parameters.AddWithValue("$id", caseId);

            return command.ExecuteScalar() as string;
        }
        catch (SqliteException)
        {
            return null;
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
            INSERT INTO projects (root_path, name, detected_language, build_system, created_at)
            VALUES ($root, $name, $language, $build, $at)
            ON CONFLICT(root_path) DO UPDATE SET
                detected_language = excluded.detected_language,
                build_system = excluded.build_system;
            SELECT id FROM projects WHERE root_path = $root;
            """;
        command.Parameters.AddWithValue("$root", Normalise(record.ProjectRoot));
        command.Parameters.AddWithValue("$name", Path.GetFileName(record.ProjectRoot.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        command.Parameters.AddWithValue("$language", (object?)record.DetectedLanguage ?? DBNull.Value);
        command.Parameters.AddWithValue("$build", (object?)record.BuildSystem ?? DBNull.Value);
        command.Parameters.AddWithValue("$at", Format(record.At));

        return (long)(command.ExecuteScalar() ?? 0L);
    }

    private void Execute(string sql)
    {
        using var command = _connection!.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Canonicalises a project root so the same checkout is one project.
    /// </summary>
    /// <remarks>
    /// A trailing separator or a different case on Windows would otherwise create a
    /// second project row, and the developer would lose their history for no visible
    /// reason.
    /// </remarks>
    private static string Normalise(string projectRoot) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot))
            .ToLowerInvariant();

    private static string Format(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseInstant(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            ? at
            : default;

    private static CaseStatus ParseStatus(string text) => text switch
    {
        "analysed" => CaseStatus.Analysed,
        "sent" => CaseStatus.Sent,
        "solved" => CaseStatus.Solved,
        "discarded" => CaseStatus.Discarded,
        _ => CaseStatus.New,
    };
}
