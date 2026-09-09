using Backstory.Domain;
using Microsoft.Data.Sqlite;

namespace Backstory.Memory;

/// <summary>Has this happened here before, and what fixed it?</summary>
/// <remarks>
/// Separated from <see cref="CaseStore"/> because recalling what happened before is a
/// different responsibility from recording what is happening now — and because Week 4
/// gave it a second question to answer. Section 9 calls case memory the one piece of
/// persistence worth building in V1: it costs almost nothing and compounds, and all of
/// that value is in not paying an agent to rediscover what a previous one already found.
/// <para>
/// The connection is borrowed, not owned, and a null one means the store is unavailable —
/// answered with no recall, because losing history is never a reason to withhold an
/// analysis.
/// </para>
/// </remarks>
internal static class PriorLookup
{
    /// <summary>
    /// Looks up an earlier occurrence of this signature in this project.
    /// </summary>
    /// <remarks>
    /// Scoped to the project (FR-019). A recall from somebody else's codebase would be
    /// worse than no recall at all.
    /// </remarks>
    internal static PriorOccurrence? Find(SqliteConnection? connection, string projectRoot, ErrorSignature signature)
    {
        if (connection is null)
        {
            return null;
        }

        try
        {
            using var command = connection.CreateCommand();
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

            var occurrence = new PriorOccurrence
            {
                CaseId = reader.GetInt64(0),
                FirstSeenAt = StoredValue.ParseInstant(reader.GetString(1)),
                LastSeenAt = StoredValue.ParseInstant(reader.GetString(2)),
                OccurrenceCount = reader.GetInt32(3),
                Status = StoredValue.ParseStatus(reader.IsDBNull(4) ? "new" : reader.GetString(4)),
            };

            reader.Close();

            return occurrence.Status == CaseStatus.Solved
                ? WithResolution(connection, occurrence, projectRoot, signature)
                : occurrence;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>
    /// Attaches what the agent did, the last time this error was solved here.
    /// </summary>
    /// <remarks>
    /// Only for a solved case, and deliberately: FR-037 says an unsolved prior must not be
    /// presented as a resolution, and a run that merely happened is not a fix. Somebody
    /// marked it solved, and that verdict is the whole reason this is worth recalling.
    /// <para>
    /// The most recent completed run wins. A case can carry several — an attempt and its
    /// follow-ups — and the last one that ran to completion is the one that was in place
    /// when the developer said it was fixed.
    /// </para>
    /// </remarks>
    private static PriorOccurrence WithResolution(SqliteConnection connection, PriorOccurrence occurrence, string projectRoot, ErrorSignature signature)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT r.explanation_text, r.diff_text
                FROM runs r
                JOIN cases c ON c.id = r.case_id
                JOIN projects p ON p.id = c.project_id
                WHERE p.root_path = $root
                  AND c.signature = $signature
                  AND c.status = 'solved'
                  AND r.outcome = 'completed'
                ORDER BY r.id DESC
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$root", StoredValue.Normalise(projectRoot));
            command.Parameters.AddWithValue("$signature", signature.Value);

            using var reader = command.ExecuteReader();

            if (!reader.Read())
            {
                return occurrence;
            }

            return occurrence with
            {
                Resolution = reader.IsDBNull(0) ? null : reader.GetString(0),
                ChangedFiles = reader.IsDBNull(1) ? [] : ChangedPaths(reader.GetString(1)),
            };
        }
        catch (SqliteException)
        {
            // The occurrence itself is still worth showing. Losing the detail costs the
            // developer a sentence, not the recall.
            return occurrence;
        }
    }

    /// <summary>The files a unified diff touches, in a stable order.</summary>
    /// <remarks>
    /// Read from the <c>+++ b/</c> headers. This is the diff Git produced when the run
    /// ended, so the paths are observed rather than claimed — but a file the agent
    /// <i>created</i> is missing from it, because an untracked file has no diff. Named as a
    /// known under-report on <see cref="PriorOccurrence.ChangedFiles"/>.
    /// </remarks>
    private static IReadOnlyList<string> ChangedPaths(string diff)
    {
        var paths = new List<string>();

        foreach (var line in diff.Split('\n'))
        {
            if (!line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                continue;
            }

            var path = line[4..].Trim();

            if (path is "/dev/null")
            {
                continue;
            }

            // Git writes "b/src/File.cs"; the prefix is Git's, not the project's.
            if (path.StartsWith("b/", StringComparison.Ordinal))
            {
                path = path[2..];
            }

            if (path.Length > 0 && !paths.Contains(path, StringComparer.Ordinal))
            {
                paths.Add(path);
            }
        }

        // Sorted because this list is rendered and put into a brief, and neither may
        // depend on the order Git happened to emit hunks in.
        paths.Sort(StringComparer.Ordinal);
        return paths;
    }
}
