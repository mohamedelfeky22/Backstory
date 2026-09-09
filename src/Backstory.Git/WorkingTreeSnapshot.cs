using System.Text;

namespace Backstory.Git;

/// <summary>What the working tree looked like at one instant.</summary>
/// <remarks>
/// Two of these — one taken before a run and one after — are how the solution knows what
/// changed. That is a deliberate choice over believing the agent: an agent's account of
/// its own edits is untrusted captured text, and it can be wrong without lying (an edit
/// that failed, a file it meant to touch, a change it reverted). Reading the tree makes
/// the claim true by construction.
/// <para>
/// <b>Backstory composes no patch and applies none.</b> This type observes; the agent
/// writes. That is Principle II's line between describing and deciding, and the reason
/// the file-write ban stays in this project's list.
/// </para>
/// <para>
/// It is honest about one thing it cannot know: a file the <i>developer</i> edited while
/// the agent worked also differs between two snapshots. Backstory cannot tell them apart
/// and does not guess, so the interface says "changed during the run" rather than
/// claiming authorship.
/// </para>
/// </remarks>
public sealed record WorkingTreeSnapshot
{
    private readonly Dictionary<string, string> _states;

    private WorkingTreeSnapshot(Dictionary<string, string> states, bool available, string? unavailableReason)
    {
        _states = states;
        Available = available;
        UnavailableReason = unavailableReason;
    }

    /// <summary>Whether Git could answer at all.</summary>
    public bool Available { get; }

    /// <summary>Why not, when it could not. Never a raw exception message.</summary>
    public string? UnavailableReason { get; }

    /// <summary>Repository-relative paths that differ from HEAD, in a stable order.</summary>
    public IReadOnlyCollection<string> Paths => _states.Keys;

    /// <summary>
    /// Reads the tree: tracked modifications and untracked files in one query.
    /// </summary>
    /// <remarks>
    /// <c>status --porcelain</c> rather than <c>diff</c>, and that is the whole reason
    /// the Git allowlist grew to five subcommands. A file the agent <b>created</b> is
    /// untracked, so it has nothing to diff against and no other permitted query can
    /// see it — while creating a file is an entirely ordinary thing for an agent to do,
    /// and FR-025 says every changed file appears.
    /// <para>
    /// <c>-z</c> because a path can contain anything, including a newline and a quote,
    /// and the human format quotes and escapes those. Captured text is exactly where a
    /// hostile filename would come from.
    /// </para>
    /// </remarks>
    public static WorkingTreeSnapshot Take(string repositoryRoot)
    {
        var result = GitCommand.Run(repositoryRoot,
            ["status", "--porcelain=v1", "-z", "--untracked-files=all", "--no-renames"]);

        if (!result.Ok)
        {
            return new WorkingTreeSnapshot(
                new Dictionary<string, string>(StringComparer.Ordinal),
                available: false,
                unavailableReason: result.Outcome switch
                {
                    GitOutcome.GitNotFound => "Git is not installed, so changes cannot be listed.",
                    GitOutcome.TimedOut => "Git took too long to list the working tree.",
                    _ => "The working tree could not be read.",
                });
        }

        return new WorkingTreeSnapshot(Parse(repositoryRoot, result.Stdout), available: true, unavailableReason: null);
    }

    /// <summary>
    /// The paths that differ between this snapshot and a later one, sorted.
    /// </summary>
    /// <remarks>
    /// A path counts as changed when it appears in only one snapshot, or when its
    /// recorded state differs between the two.
    /// <para>
    /// That state is deliberately more than the porcelain code, and this is the case it
    /// exists for: <b>a file the developer had already modified and the agent then edits
    /// again</b> carries <c>" M"</c> at both ends. On the status letter alone it would be
    /// invisible — and it is the commonest shape in this product, because the file with
    /// uncommitted changes is the one ranked first and handed to the agent. The size and
    /// write time stand in for content, which separates the two cases without reading
    /// every dirty file in the repository.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> ChangedSince(WorkingTreeSnapshot before)
    {
        var changed = new List<string>();

        foreach (var (path, state) in _states)
        {
            if (!before._states.TryGetValue(path, out var was) || !string.Equals(was, state, StringComparison.Ordinal))
            {
                changed.Add(path);
            }
        }

        // A path that was dirty before and is clean now was also changed during the run:
        // the agent reverted it, or committed it. Either is worth showing.
        foreach (var path in before._states.Keys)
        {
            if (!_states.ContainsKey(path))
            {
                changed.Add(path);
            }
        }

        // Sorted because dictionary enumeration order is not guaranteed and this list is
        // rendered. Determinism is a style rule here, not just a test.
        changed.Sort(StringComparer.Ordinal);
        return changed;
    }

    /// <summary>Whether a path is untracked, and so new during this run.</summary>
    public bool IsUntracked(string path) =>
        _states.TryGetValue(path, out var state) && state.StartsWith("??", StringComparison.Ordinal);

    private static Dictionary<string, string> Parse(string repositoryRoot, string porcelain)
    {
        var states = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var entry in porcelain.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // "XY path" — two status characters, a space, then the path verbatim.
            if (entry.Length < 4)
            {
                continue;
            }

            var code = entry[..2];
            var path = entry[3..];

            states[path] = $"{code}|{Stamp(repositoryRoot, path)}";
        }

        return states;
    }

    /// <summary>Size and write time, standing in for content.</summary>
    /// <remarks>
    /// Not a hash: hashing every dirty file on both sides of a run would read the whole
    /// changed working set twice, and the question being asked is only "is this the same
    /// file it was a moment ago". Size and write time answer it for every edit an agent
    /// or an editor makes.
    /// <para>
    /// A file that vanished between the status call and this one reads as absent rather
    /// than throwing — the tree is being changed by another process by design, and a
    /// snapshot that crashed because it lost a race would take the whole solution with it.
    /// </para>
    /// </remarks>
    private static string Stamp(string repositoryRoot, string path)
    {
        try
        {
            var info = new FileInfo(Path.Combine(repositoryRoot, path));

            return info.Exists
                ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}"
                : "absent";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "unreadable";
        }
    }

    /// <summary>A snapshot of nothing, for a project that is not a Git working tree.</summary>
    public static WorkingTreeSnapshot Unavailable(string reason) =>
        new(new Dictionary<string, string>(StringComparer.Ordinal), available: false, unavailableReason: reason);

    /// <summary>The unified diff for one path, read rather than composed.</summary>
    /// <remarks>
    /// Both the working tree and the index, because an agent that ran <c>git add</c> has
    /// still changed the file. Untracked files have no diff at all, and the caller shows
    /// them as new rather than as an empty change.
    /// </remarks>
    public static string DiffFor(string repositoryRoot, string path)
    {
        var unstaged = GitCommand.Run(repositoryRoot,
            ["diff", "--unified=3", "--no-textconv", "--no-ext-diff", "--", path]);

        var staged = GitCommand.Run(repositoryRoot,
            ["diff", "--cached", "--unified=3", "--no-textconv", "--no-ext-diff", "--", path]);

        var combined = new StringBuilder();

        if (unstaged.Ok && unstaged.Stdout.Length > 0)
        {
            combined.Append(unstaged.Stdout);
        }

        if (staged.Ok && staged.Stdout.Length > 0)
        {
            if (combined.Length > 0)
            {
                combined.Append('\n');
            }

            combined.Append(staged.Stdout);
        }

        return combined.ToString();
    }
}
