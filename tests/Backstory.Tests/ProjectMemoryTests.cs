using System.Text.Json;
using System.Text.Json.Nodes;
using Backstory.Domain;
using Backstory.Memory;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>Choosing a project is using it.</summary>
/// <remarks>
/// FR-003 says the chosen project is remembered and reopened, and until Week 3's
/// convergence pass that was only true once something had been analysed in it: the store
/// heard about a project through <c>CaseStore.Record</c> and nowhere else, so a developer
/// who picked a folder, read the detection line and closed the window was asked for a
/// folder again next time, having already answered.
/// <para>
/// The tests below are written from that failure rather than from the fix, which is why
/// they all turn on the same distinction: chosen, but not yet pasted into.
/// </para>
/// </remarks>
public sealed class ProjectMemoryTests : IDisposable
{
    private static readonly DateTimeOffset Chosen = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "backstory-projects-" + Guid.NewGuid().ToString("N"));

    private readonly string _alpha;
    private readonly string _beta;

    public ProjectMemoryTests()
    {
        _alpha = Make("alpha", git: true);
        _beta = Make("beta", git: false);
    }

    private string Make(string name, bool git)
    {
        var root = Path.Combine(_directory, name);
        Directory.CreateDirectory(Path.Combine(root, "src"));

        File.WriteAllText(Path.Combine(root, $"{name}.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(root, "src", "Thing.cs"), "class Thing { }\n");

        if (git)
        {
            Directory.CreateDirectory(Path.Combine(root, ".git"));
        }

        return root;
    }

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

    private string StorePath => Path.Combine(_directory, "cases.db");

    private static ProjectInfo Info(string root, bool git) => new()
    {
        Root = root,
        IsGitWorkingTree = git,
        DetectedLanguage = Language.CSharp,
        BuildSystem = Backstory.Domain.BuildSystem.DotNet,
    };

    /// <summary>The failure this exists to prevent, stated directly.</summary>
    [Fact]
    public void AProjectChosenAndNeverAnalysedInIsStillRemembered()
    {
        using (var store = new CaseStore(StorePath))
        {
            Assert.True(store.IsAvailable, store.Unavailable);
            Assert.True(store.RememberProject(Info(_alpha, git: true), Chosen));
        }

        using var reopened = new CaseStore(StorePath);
        var project = Assert.Single(reopened.History.ListProjects());

        Assert.Equal(_alpha.ToLowerInvariant(), project.Root.ToLowerInvariant());
        Assert.Equal("alpha", project.Name);
        Assert.Equal(Chosen, project.LastUsedAt);
    }

    /// <summary>
    /// The most recently chosen project is the one reopened, which is what
    /// <c>ServeCommand</c> reads.
    /// </summary>
    [Fact]
    public void TheMostRecentlyChosenProjectComesFirst()
    {
        using (var store = new CaseStore(StorePath))
        {
            store.RememberProject(Info(_alpha, git: true), Chosen);
            store.RememberProject(Info(_beta, git: false), Chosen.AddMinutes(5));
        }

        using var reopened = new CaseStore(StorePath);

        Assert.Equal("beta", reopened.History.ListProjects().First().Name);
    }

    /// <summary>Choosing the same project again moves it back to the front.</summary>
    /// <remarks>
    /// The case the derived ordering could never answer: <c>MAX(cases.created_at)</c> does
    /// not move when a developer switches back to a project they have not pasted into
    /// since.
    /// </remarks>
    [Fact]
    public void ChoosingAProjectAgainMakesItTheMostRecent()
    {
        using (var store = new CaseStore(StorePath))
        {
            store.RememberProject(Info(_alpha, git: true), Chosen);
            store.RememberProject(Info(_beta, git: false), Chosen.AddMinutes(5));
            store.RememberProject(Info(_alpha, git: true), Chosen.AddMinutes(10));
        }

        using var reopened = new CaseStore(StorePath);

        Assert.Equal("alpha", reopened.History.ListProjects().First().Name);
    }

    /// <summary>Remembering a choice records a project and not a case.</summary>
    /// <remarks>
    /// The developer has not shown Backstory an error yet. A case invented to carry the
    /// choice would inflate the occurrence counts, the recent list and "seen here before"
    /// — every question the store exists to answer.
    /// </remarks>
    [Fact]
    public void RememberingAProjectRecordsNoCase()
    {
        using var store = new CaseStore(StorePath);
        store.RememberProject(Info(_alpha, git: true), Chosen);

        Assert.Empty(store.History.ListRecentCases(_alpha, 10));
    }

    /// <summary>Choosing twice leaves one project, not two.</summary>
    [Fact]
    public void RememberingTheSameProjectTwiceDoesNotDuplicateIt()
    {
        using var store = new CaseStore(StorePath);

        store.RememberProject(Info(_alpha, git: true), Chosen);
        store.RememberProject(Info(_alpha, git: true), Chosen.AddMinutes(1));

        Assert.Single(store.History.ListProjects());
    }

    /// <summary>An unavailable store costs the reopen and nothing else.</summary>
    /// <remarks>
    /// The caller ignores the result deliberately: a developer who just chose a folder
    /// should get the folder, whatever the store is doing.
    /// </remarks>
    [Fact]
    public void AnUnavailableStoreRefusesQuietly()
    {
        var unusable = Path.Combine(_directory, "alpha", "alpha.csproj");

        using var store = new CaseStore(unusable);

        Assert.False(store.IsAvailable);
        Assert.False(store.RememberProject(Info(_alpha, git: true), Chosen));
    }

    /// <summary>
    /// A store written before Week 3 gains the column without losing its order.
    /// </summary>
    /// <remarks>
    /// `CREATE TABLE IF NOT EXISTS` does nothing to a table that already exists, so the
    /// column arrives by migration. Old rows carry no timestamp of their own and fall back
    /// to the newest case — the value they were always ordered by.
    /// </remarks>
    [Fact]
    public void AStoreFromBeforeTheColumnExistedStillOpens()
    {
        var legacy = Path.Combine(_directory, "legacy.db");

        // A first open creates the schema as it is now; drop the column back out to make
        // the file look like one Week 2 wrote, then reopen.
        using (var store = new CaseStore(legacy))
        {
            Assert.True(store.IsAvailable, store.Unavailable);
            store.RememberProject(Info(_alpha, git: true), Chosen);
        }

        DropLastUsedAt(legacy);

        using var migrated = new CaseStore(legacy);

        Assert.True(migrated.IsAvailable, migrated.Unavailable);

        var project = Assert.Single(migrated.History.ListProjects());
        Assert.Equal("alpha", project.Name);

        // The column came back, so a choice recorded now is remembered.
        Assert.True(migrated.RememberProject(Info(_alpha, git: true), Chosen.AddHours(1)));
        Assert.Equal(Chosen.AddHours(1), migrated.History.ListProjects().Single().LastUsedAt);
    }

    private static void DropLastUsedAt(string databasePath)
    {
        var builder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
        };

        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(builder.ToString());
        connection.Open();

        using var drop = connection.CreateCommand();
        drop.CommandText = "ALTER TABLE projects DROP COLUMN last_used_at;";
        drop.ExecuteNonQuery();
    }

    /// <summary>
    /// FR-004: the interface is given what it needs to offer a one-click switch.
    /// </summary>
    /// <remarks>
    /// The endpoint already returned this list before the chooser rendered it, which is
    /// exactly how the gap survived: the data was on the wire and nothing displayed it.
    /// </remarks>
    [Fact]
    public void TheProjectsEndpointListsWhatTheChooserNeeds()
    {
        using (var store = new CaseStore(StorePath))
        {
            store.RememberProject(Info(_alpha, git: true), Chosen);
            store.RememberProject(Info(_beta, git: false), Chosen.AddMinutes(5));
        }

        var state = new UiState(StorePath, _alpha);
        var listed = JsonNode.Parse(state.Projects.List().Text)!["projects"]!.AsArray();

        Assert.Equal(2, listed.Count);

        foreach (var project in listed)
        {
            Assert.NotNull(project!["root"]);
            Assert.NotNull(project["name"]);

            // T075: the contract shows this on every entry, and the chooser tells two
            // checkouts apart with it.
            Assert.NotNull(project["is_git_working_tree"]);
        }
    }

    /// <summary>The Git flag is answered from disk, so it cannot go stale.</summary>
    /// <remarks>
    /// A project is cloned, archived or moved between the run that recorded it and the run
    /// that lists it. A stored "yes" would put a claim on screen the folder no longer
    /// supports.
    /// </remarks>
    [Fact]
    public void TheGitFlagReflectsTheFolderAsItIsNow()
    {
        using (var store = new CaseStore(StorePath))
        {
            store.RememberProject(Info(_alpha, git: true), Chosen);
            store.RememberProject(Info(_beta, git: false), Chosen.AddMinutes(1));
        }

        var state = new UiState(StorePath, null);
        var listed = JsonNode.Parse(state.Projects.List().Text)!["projects"]!.AsArray();

        Assert.True(Find(listed, "alpha")["is_git_working_tree"]!.GetValue<bool>());
        Assert.False(Find(listed, "beta")["is_git_working_tree"]!.GetValue<bool>());

        // The working tree goes away; the next listing says so.
        Directory.Delete(Path.Combine(_alpha, ".git"), recursive: true);

        var again = JsonNode.Parse(new UiState(StorePath, null).Projects.List().Text)!["projects"]!.AsArray();
        Assert.False(Find(again, "alpha")["is_git_working_tree"]!.GetValue<bool>());
    }

    /// <summary>Choosing a project through the endpoint remembers it.</summary>
    [Fact]
    public void ChoosingAProjectThroughTheEndpointRemembersIt()
    {
        var state = new UiState(StorePath, null);

        var response = state.Projects.Choose(JsonSerializer.Serialize(new { root = _alpha }));
        Assert.Equal(200, response.Status);

        using var store = new CaseStore(StorePath);
        var project = Assert.Single(store.History.ListProjects());

        Assert.Equal("alpha", project.Name);
        Assert.NotNull(project.LastUsedAt);
    }

    /// <summary>A folder that cannot be used is not remembered.</summary>
    /// <remarks>
    /// FR-005 says the reason is stated and another folder can be chosen. Recording the
    /// rejected one would offer it back on the next run as though it had worked.
    /// </remarks>
    [Fact]
    public void AFolderThatCannotBeUsedIsNotRemembered()
    {
        var state = new UiState(StorePath, null);

        var response = state.Projects.Choose(
            JsonSerializer.Serialize(new { root = Path.Combine(_directory, "not-here") }));

        Assert.Equal(400, response.Status);

        using var store = new CaseStore(StorePath);
        Assert.Empty(store.History.ListProjects());
    }

    private static JsonNode Find(JsonArray listed, string name) =>
        listed.Single(p => p!["name"]!.GetValue<string>() == name)!;
}
