using System.Text.RegularExpressions;
using Backstory.Memory;
using Microsoft.Data.Sqlite;

namespace Backstory.Tests;

/// <summary>The store's shape is a contract, so it is read rather than restated.</summary>
/// <remarks>
/// <c>JsonContractTests</c> exists because a hand-written list of field names let the
/// analysis document's schema sit at version 1 while the code emitted five properties it
/// did not declare. The same thing then happened to the store: Week 3 added
/// <c>projects.last_used_at</c> and <c>contracts/store-schema.sql</c> kept describing the
/// table without it, because <b>nothing read that file</b>. A convergence pass found it;
/// this is what would have found it sooner.
/// <para>
/// Asserted against a real database rather than against the DDL string, so the migration
/// path is covered by the same test: a column added to <c>StoreSchema.Ddl</c> and not to
/// <see cref="StoreSchema"/>'s migration would pass a source-text comparison and fail
/// here, which is the right way round.
/// </para>
/// </remarks>
public sealed class StoreSchemaContractTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-schema-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    /// <summary>The contract as shipped in the Week 2 specification.</summary>
    private static string ContractPath => Path.Combine(
        TestPaths.RepositoryRoot, "specs", "002-git-ranking-brief", "contracts", "store-schema.sql");

    /// <summary>Every table the contract declares, and the columns it gives each one.</summary>
    private static Dictionary<string, List<string>> Declared()
    {
        var sql = File.ReadAllText(ContractPath);
        var tables = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (Match table in Regex.Matches(
            sql,
            @"CREATE TABLE IF NOT EXISTS\s+(\w+)\s*\((.*?)\n\);",
            RegexOptions.Singleline))
        {
            var columns = new List<string>();

            foreach (var line in table.Groups[2].Value.Split('\n'))
            {
                // Strip the trailing comment, then take the first word: the column name.
                var text = line.Split("--")[0].Trim();

                if (text.Length == 0
                    || text.StartsWith("PRIMARY KEY", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("FOREIGN KEY", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("UNIQUE", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

                if (!string.IsNullOrEmpty(name))
                {
                    columns.Add(name);
                }
            }

            tables[table.Groups[1].Value] = columns;
        }

        return tables;
    }

    /// <summary>The columns a real store actually has, after creation and migration.</summary>
    private List<string> Actual(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table);";
        command.Parameters.AddWithValue("$table", table);

        var columns = new List<string>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private SqliteConnection OpenRealStore()
    {
        var path = Path.Combine(_directory, "cases.db");

        // Create it through CaseStore, so the schema under test is the one that ships,
        // migration included.
        using (var store = new CaseStore(path))
        {
            Assert.True(store.IsAvailable, store.Unavailable);
        }

        var builder = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
        var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>
    /// <b>Every column the store has is declared, and every column declared exists.</b>
    /// </summary>
    /// <remarks>
    /// Both directions, for the reason the JSON contract test gives: a check that only
    /// looks for missing columns cannot notice one that has appeared, and appearing
    /// undeclared is exactly how <c>last_used_at</c> drifted.
    /// </remarks>
    [Fact]
    public void TheShippedSchemaMatchesTheContract()
    {
        using var connection = OpenRealStore();
        var declared = Declared();

        Assert.NotEmpty(declared);

        foreach (var (table, expected) in declared)
        {
            var actual = Actual(connection, table);

            Assert.True(actual.Count > 0, $"the contract declares table {table}, which the store does not create.");

            var missing = expected.Except(actual, StringComparer.Ordinal).ToList();
            var undeclared = actual.Except(expected, StringComparer.Ordinal).ToList();

            Assert.True(missing.Count == 0,
                $"{table} is missing columns the contract declares: {string.Join(", ", missing)}.");

            Assert.True(undeclared.Count == 0,
                $"{table} has columns the contract does not declare: {string.Join(", ", undeclared)}. "
                + "Edit specs/002-git-ranking-brief/contracts/store-schema.sql in the same change.");
        }
    }

    /// <summary>The tables the store creates are the tables the contract knows about.</summary>
    [Fact]
    public void TheStoreCreatesNoTableTheContractDoesNotDeclare()
    {
        using var connection = OpenRealStore();

        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';";

        var actual = new List<string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                actual.Add(reader.GetString(0));
            }
        }

        var undeclared = actual.Except(Declared().Keys, StringComparer.Ordinal).ToList();

        Assert.True(undeclared.Count == 0,
            "the store creates tables the contract does not declare: " + string.Join(", ", undeclared));
    }

    /// <summary>
    /// The column Week 3 added is present on a store created fresh today.
    /// </summary>
    /// <remarks>
    /// Named separately from the comparison above because it is the specific guarantee
    /// FR-003 rests on, and a reader looking for "is the project remembered" should find a
    /// test that says so rather than a general shape check that happens to cover it.
    /// </remarks>
    [Fact]
    public void ANewStoreHasTheColumnThatRemembersAProject()
    {
        using var connection = OpenRealStore();

        Assert.Contains("last_used_at", Actual(connection, "projects"));
    }
}
