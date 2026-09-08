using System.Text;
using Backstory.Analysis;
using Backstory.Domain;

namespace Backstory.Tests;

/// <summary>
/// The repository states a developer is actually in when something breaks.
/// </summary>
/// <remarks>
/// None of these are exotic. A CI checkout is shallow and usually detached; a
/// bisect or a stopped rebase is a Tuesday; a file created ten minutes ago is
/// untracked; a repository someone just started has no commits; and commit metadata
/// is a byte string that Git never promised was UTF-8.
/// <para>
/// The contract for every one of them is the same, and it is Principle VII: the
/// analysis completes, and any Git evidence it could not gather says why. A crash
/// would be the worst outcome, but silently reporting "no recent commits" for a file
/// Git was never able to look at is close behind — a developer who cannot tell
/// "nothing changed" from "we could not look" has been told nothing.
/// </para>
/// </remarks>
public sealed class GitEdgeCaseTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 9, 8, 12, 0, 0, TimeSpan.Zero);

    private const string Source =
        "namespace Sample;\n\npublic sealed class Widget\n{\n    public string Describe() => null!;\n}\n";

    private const string Trace =
        "System.NullReferenceException: Object reference not set to an instance of an object.\n"
        + "   at Sample.Widget.Describe() in /build/src/Widget.cs:line 5\n";

    private readonly GitRepositoryFixture _repo = new();
    private readonly List<string> _scratch = [];

    public GitEdgeCaseTests() =>
        Assert.True(_repo.GitAvailable, "git is not on PATH; every test here is about git.");

    public void Dispose()
    {
        _repo.Dispose();

        foreach (var directory in _scratch)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
            {
                // A leftover temp directory is not worth failing a test over.
            }
        }
    }

    private string NewScratchDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "backstory-edge-" + Guid.NewGuid().ToString("N"));
        _scratch.Add(path);
        return path;
    }

    private static AnalysisResult Analyse(string projectRoot) =>
        AnalysisPipeline.Run(new AnalysisOptions
        {
            ProjectRoot = projectRoot,
            Input = Trace,
            Now = Now,
            IncludeGit = true,

            // The store is stateful and has its own tests. These are about Git.
            IncludeMemory = false,
        });

    /// <summary>
    /// The contract every case below shares: it completed, and it explained itself.
    /// </summary>
    private static AnalysisResult AnalyseAndAssertExplained(string projectRoot)
    {
        var result = Analyse(projectRoot);

        Assert.Null(result.Validate());
        Assert.NotEmpty(result.GitEvidence);

        foreach (var evidence in result.GitEvidence)
        {
            if (evidence.Availability == GitAvailability.Available)
            {
                // "Available" is a claim that Git answered. An answer with nothing in
                // it is how an untracked file comes to look like a file nobody has
                // touched in a week - the same absence, told as a fact.
                Assert.True(
                    evidence.Attribution is not null
                    || evidence.RecentCommits.Count > 0
                    || evidence.WorkingChange is { HasChanges: true },
                    $"{evidence.Path} is reported available and carries nothing, "
                    + "which is indistinguishable from a file git was never able to read.");
            }
            else
            {
                Assert.False(
                    string.IsNullOrWhiteSpace(evidence.Reason),
                    $"{evidence.Path} is {evidence.Availability} and says nothing about why.");
            }
        }

        return result;
    }

    /// <summary>A repository somebody has just run <c>git init</c> in.</summary>
    /// <remarks>
    /// HEAD points at a branch that does not exist yet, so every history query fails.
    /// The file is real and resolves; only Git has nothing to say about it.
    /// </remarks>
    [Fact]
    public void AnEmptyRepositoryIsReportedRatherThanCrashed()
    {
        _repo.Write("src/Widget.cs", Source);

        var result = AnalyseAndAssertExplained(_repo.Root);

        Assert.Equal(1, result.ResolvedCount);

        var evidence = Assert.Single(result.GitEvidence);
        Assert.Equal(GitAvailability.QueryFailed, evidence.Availability);
        Assert.Contains("no commits", evidence.Reason!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file created since the last commit, which Git cannot blame.</summary>
    [Fact]
    public void AnUntrackedFileSaysItCouldNotBeAttributed()
    {
        _repo.Write("README.md", "placeholder\n");
        _repo.Commit("initial");

        // Written after the commit and never added: git knows nothing about it.
        _repo.Write("src/Widget.cs", Source);

        var result = AnalyseAndAssertExplained(_repo.Root);
        var evidence = Assert.Single(result.GitEvidence);

        Assert.NotEqual(GitAvailability.Available, evidence.Availability);
        Assert.Empty(evidence.RecentCommits);
    }

    /// <summary>What a CI agent checks out, and where most build failures happen.</summary>
    [Fact]
    public void ADetachedHeadStillProducesEvidence()
    {
        _repo.Write("src/Widget.cs", Source);
        _repo.Commit("initial");

        _repo.Write("src/Widget.cs", Source.Replace("null!", "null!.ToString()", StringComparison.Ordinal));
        _repo.Commit("second");

        var head = _repo.Git("rev-parse", "HEAD");
        Assert.True(head.Ok, head.Stderr);

        var checkout = _repo.Git("checkout", "--detach", head.Stdout.Trim());
        Assert.True(checkout.Ok, checkout.Stderr);

        var result = AnalyseAndAssertExplained(_repo.Root);
        var evidence = Assert.Single(result.GitEvidence);

        // Detaching HEAD changes which ref is checked out, not what history exists.
        Assert.Equal(GitAvailability.Available, evidence.Availability);
        Assert.NotEmpty(evidence.RecentCommits);
    }

    /// <summary>
    /// A rebase stopped on a conflict — a state a developer is often in precisely
    /// when they paste an error.
    /// </summary>
    [Fact]
    public void AStoppedRebaseDoesNotStopTheAnalysis()
    {
        _repo.Write("src/Widget.cs", Source);
        _repo.Commit("initial");

        Assert.True(_repo.Git("checkout", "-b", "feature").Ok);
        _repo.Write("src/Widget.cs", Source.Replace("Describe", "DescribeOnFeature", StringComparison.Ordinal));
        _repo.Commit("feature edit");

        Assert.True(_repo.Git("checkout", "main").Ok);
        _repo.Write("src/Widget.cs", Source.Replace("Describe", "DescribeOnMain", StringComparison.Ordinal));
        _repo.Commit("main edit");

        Assert.True(_repo.Git("checkout", "feature").Ok);

        // Expected to fail: the conflict is the point, and it leaves the repository
        // mid-rebase with a detached HEAD and rebase state on disk.
        var rebase = _repo.Git("rebase", "main");
        Assert.False(rebase.Ok, "the rebase was meant to conflict; the edge case did not occur.");

        var inProgress = Directory.Exists(Path.Combine(_repo.Root, ".git", "rebase-merge"))
                      || Directory.Exists(Path.Combine(_repo.Root, ".git", "rebase-apply"));

        Assert.True(inProgress, "git did not leave rebase state on disk; the edge case did not occur.");

        var result = AnalyseAndAssertExplained(_repo.Root);

        Assert.Equal(1, result.ResolvedCount);
    }

    /// <summary>
    /// A CI checkout, where history is deliberately absent rather than missing.
    /// </summary>
    /// <remarks>
    /// The interesting property is that a shallow clone does not fail — it answers
    /// with the truncated history it has. Reporting that as "no recent commits" is
    /// wrong in the same way as reporting it for an untracked file, but Git itself
    /// draws no distinction here, so the assertion is that blame still attributes and
    /// nothing crashes.
    /// </remarks>
    [Fact]
    public void AShallowCloneProducesEvidenceFromTheHistoryItHas()
    {
        _repo.Write("src/Widget.cs", Source);
        _repo.Commit("initial");

        _repo.Write("src/Widget.cs", Source.Replace("null!", "null!.ToString()", StringComparison.Ordinal));
        _repo.Commit("second");

        var destination = NewScratchDirectory();
        var clone = _repo.Git("clone", "--depth", "1", _repo.CloneUrl, destination);
        Assert.True(clone.Ok, clone.Stderr);

        Assert.True(
            File.Exists(Path.Combine(destination, ".git", "shallow")),
            "the clone is not shallow; the edge case did not occur.");

        var result = AnalyseAndAssertExplained(destination);
        var evidence = Assert.Single(result.GitEvidence);

        Assert.Equal(GitAvailability.Available, evidence.Availability);
        Assert.NotNull(evidence.Attribution);
    }

    /// <summary>
    /// Commit metadata is a byte string, and Git never promised it was UTF-8.
    /// </summary>
    /// <remarks>
    /// Git stores the message bytes exactly as given. A repository whose contributors
    /// used a Latin-1 editor carries commit subjects that are not valid UTF-8, and a
    /// decoder that threw on them would take out the whole analysis over a commit
    /// message. Replacement characters are the right answer: the subject is degraded,
    /// legible, and cannot be mistaken for the original.
    /// </remarks>
    [Fact]
    public void NonUtf8CommitMetadataDegradesRatherThanThrowing()
    {
        _repo.Write("src/Widget.cs", Source);

        // "café patch" in Latin-1: the 0xE9 byte is not valid UTF-8 on its own.
        var message = Encoding.Latin1.GetBytes("café patch\n");
        var messagePath = _repo.WriteBytes("commit-message.txt", message);

        Assert.True(_repo.Git("add", "-A").Ok);

        var commit = _repo.Git("commit", "-F", messagePath, "--no-verify");
        Assert.True(commit.Ok, commit.Stderr);

        var result = AnalyseAndAssertExplained(_repo.Root);
        var evidence = Assert.Single(result.GitEvidence);

        Assert.Equal(GitAvailability.Available, evidence.Availability);
        Assert.NotNull(evidence.Attribution);

        // Decoded, not dropped, and not thrown over.
        Assert.NotEmpty(evidence.Attribution!.Summary);
        Assert.Contains("caf", evidence.Attribution.Summary, StringComparison.Ordinal);
    }

    /// <summary>A project that is simply not a repository at all.</summary>
    [Fact]
    public void ADirectoryThatIsNotARepositorySaysSo()
    {
        var plain = NewScratchDirectory();
        Directory.CreateDirectory(Path.Combine(plain, "src"));
        File.WriteAllText(Path.Combine(plain, "src", "Widget.cs"), Source);

        var result = AnalyseAndAssertExplained(plain);
        var evidence = Assert.Single(result.GitEvidence);

        Assert.Equal(GitAvailability.NotARepository, evidence.Availability);
    }
}
