using Backstory.Analysis;
using Backstory.Domain;
using Backstory.Memory;
using Microsoft.Data.Sqlite;

namespace Backstory.Tests;

/// <summary>
/// FR-016: what the store keeps of a finished analysis.
/// </summary>
/// <remarks>
/// Build Spec Section 10 defines five tables. Recording only the project and the case
/// makes the store a counter — it knows an error happened and nothing about what was
/// found — and Week 4 reads the frames and evidence back to show a developer what the
/// agent was told last time. These tests assert against the database file itself rather
/// than against the store's own API, because the failure they exist to catch is a table
/// that is created and never written.
/// </remarks>
public sealed class CasePersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly GitRepositoryFixture _repo = new();

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-persist-" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "cases.db");

    public void Dispose()
    {
        _repo.Dispose();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    /// <summary>Builds a repository the returned trace resolves into.</summary>
    private string BuildRepositoryAndTrace()
    {
        _repo.Write("src/Orders/OrderService.cs",
            "namespace Sample.Orders;\n\npublic sealed class OrderService\n{\n    public string Find(int id) => null!;\n}\n");

        _repo.Commit("initial");

        // An uncommitted edit on the failing line, so there is git evidence worth
        // recording rather than an empty list that would pass vacuously.
        _repo.Write("src/Orders/OrderService.cs",
            "namespace Sample.Orders;\n\npublic sealed class OrderService\n{\n    public string Find(int id) => null!.ToString();\n}\n");

        return "System.InvalidOperationException: Order 4417 not found\n"
             + "   at Sample.Orders.OrderService.Find(Int32 id) in /build/src/Orders/OrderService.cs:line 5\n";
    }

    private AnalysisResult Analyse(string trace, IReadOnlyList<string>? denyList = null) =>
        AnalysisPipeline.Run(new AnalysisOptions
        {
            ProjectRoot = _repo.Root,
            Input = trace,
            Now = Now,
            IncludeGit = true,
            IncludeMemory = true,
            StorePath = DatabasePath,
            DenyList = denyList ?? [],
        });

    private long CountOf(string table)
    {
        using var connection = OpenReader();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    private string TextOf(string sql)
    {
        using var connection = OpenReader();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()?.ToString() ?? string.Empty;
    }

    private SqliteConnection OpenReader()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };

        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>
    /// The gap this closed: three of the five tables were created and never written.
    /// </summary>
    [Fact]
    public void RecordsTheFramesAndEvidenceAndNotOnlyTheCase()
    {
        Assert.True(_repo.GitAvailable, "git is not on PATH; this test is about git evidence.");

        var result = Analyse(BuildRepositoryAndTrace());

        Assert.NotNull(result.CaseId);
        Assert.Equal(1, CountOf("projects"));
        Assert.Equal(1, CountOf("cases"));

        // One row per parsed frame, resolved or not: an unresolved frame is part of
        // what the analysis saw, and dropping it would misreport the trace.
        Assert.Equal(result.Frames.Count, CountOf("frames"));
        Assert.True(result.Frames.Count > 0, "the trace parsed no frames, so the assertion above is vacuous.");

        Assert.True(CountOf("evidence") >= 1);
    }

    /// <summary>Each kind of evidence gets its own row, not one merged blob.</summary>
    [Fact]
    public void SeparatesEvidenceByKind()
    {
        Assert.True(_repo.GitAvailable, "git is not on PATH; this test is about git evidence.");

        var result = Analyse(BuildRepositoryAndTrace());

        Assert.NotEmpty(result.GitEvidence);
        Assert.NotEmpty(result.Suspects);

        var kinds = new List<string>();

        using (var connection = OpenReader())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT kind FROM evidence ORDER BY kind;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                kinds.Add(reader.GetString(0));
            }
        }

        Assert.Equal(["code_window", "git_blame", "suspects"], kinds);
    }

    /// <summary>The frame row carries what the resolver decided, not only the raw text.</summary>
    [Fact]
    public void RecordsTheResolvedPathAndLineForEachFrame()
    {
        var result = Analyse(BuildRepositoryAndTrace());
        var frame = result.Frames.Single(f => f.Resolved);

        using var connection = OpenReader();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT ordinal, line, is_user_code, resolved_path FROM frames WHERE resolved_path IS NOT NULL;";

        using var reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal(frame.Ordinal, reader.GetInt32(0));
        Assert.Equal(frame.Line, reader.GetInt32(1));
        Assert.Equal(1, reader.GetInt32(2));
        Assert.Equal(frame.ResolvedPath, reader.GetString(3));
    }

    /// <summary>
    /// Principle VIII, at the longest-lived exposure the product has.
    /// </summary>
    /// <remarks>
    /// A brief is printed and gone. The store sits in a developer's home directory
    /// indefinitely, so an unredacted secret written into an evidence payload outlives
    /// every other copy of it. The evidence is written from the already-redacted result
    /// for exactly this reason, and this asserts against the file rather than the
    /// in-memory object so that it survives the day someone writes a raw stage output
    /// instead.
    /// </remarks>
    [Fact]
    public void NeverWritesASecretIntoAnEvidencePayload()
    {
        const string secret = "sk-live-51HxSuPeRsEcReTvAlUe";

        _repo.Write("src/Orders/OrderService.cs",
            "namespace Sample.Orders;\n\npublic sealed class OrderService\n{\n"
            + "    private const string Key = \"" + secret + "\";\n\n"
            + "    public string Find(int id) => null!;\n}\n");

        _repo.Commit("initial");

        var trace = "System.InvalidOperationException: Order 4417 not found\n"
                  + "   at Sample.Orders.OrderService.Find(Int32 id) in /build/src/Orders/OrderService.cs:line 7\n";

        Analyse(trace, [secret]);

        var payloads = TextOf("SELECT group_concat(payload_json, ' ') FROM evidence;");
        var raw = TextOf("SELECT group_concat(raw, ' ') FROM frames;");
        var input = TextOf("SELECT group_concat(raw_input, ' ') FROM cases;");

        Assert.DoesNotContain(secret, payloads, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, input, StringComparison.Ordinal);
    }

    /// <summary>A run row is what makes "the brief was truncated" answerable later.</summary>
    [Fact]
    public void RecordsTheBriefAsARun()
    {
        var result = Analyse(BuildRepositoryAndTrace());
        var caseId = result.CaseId!.Value;

        using (var store = new CaseStore(DatabasePath))
        {
            store.RecordRun(caseId, "# Brief\n\nsomething", 42, 3, Now);
        }

        Assert.Equal(1, CountOf("runs"));

        using var connection = OpenReader();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT case_id, brief_text, token_estimate, redaction_count, agent_label FROM runs;";

        using var reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal(caseId, reader.GetInt64(0));
        Assert.Equal("# Brief\n\nsomething", reader.GetString(1));
        Assert.Equal(42, reader.GetInt32(2));
        Assert.Equal(3, reader.GetInt32(3));

        // Week 4 supplies the agent. Until then the column is honestly empty rather
        // than carrying a placeholder that would read as a real run.
        Assert.True(reader.IsDBNull(4));
    }

    /// <summary>
    /// The lookup still runs before the record, or every error would find itself.
    /// </summary>
    /// <remarks>
    /// Moving the write to the end of the pipeline is precisely the change that could
    /// have broken this, so it is asserted rather than assumed.
    /// </remarks>
    [Fact]
    public void DoesNotReportTheCurrentRunAsItsOwnPriorOccurrence()
    {
        var trace = BuildRepositoryAndTrace();

        Assert.Null(Analyse(trace).PriorOccurrence);

        var second = Analyse(trace);

        Assert.NotNull(second.PriorOccurrence);
        Assert.Equal(1, second.PriorOccurrence!.OccurrenceCount);
    }

    /// <summary>Turning memory off writes nothing at all.</summary>
    [Fact]
    public void WritesNothingWhenMemoryIsOff()
    {
        var result = AnalysisPipeline.Run(new AnalysisOptions
        {
            ProjectRoot = _repo.Root,
            Input = BuildRepositoryAndTrace(),
            Now = Now,
            IncludeGit = false,
            IncludeMemory = false,
            StorePath = DatabasePath,
        });

        Assert.Null(result.CaseId);
        Assert.False(File.Exists(DatabasePath));
    }
}
