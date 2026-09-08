using System.Globalization;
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
