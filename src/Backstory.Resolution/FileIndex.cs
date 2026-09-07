namespace Backstory.Resolution;

/// <summary>Maps filenames to the project files that bear them.</summary>
/// <remarks>
/// One walk builds it; every frame lookup is then a hash hit plus a scan of a
/// handful of candidates. That is what keeps a full analysis inside the two-second
/// budget on a repository of any realistic size.
/// </remarks>
public sealed class FileIndex
{
    /// <summary>
    /// Directories that are never indexed.
    /// </summary>
    /// <remarks>
    /// A correctness rule, not an optimisation. bin and obj hold copies and
    /// generated variants of source files; indexing them manufactures ties in the
    /// longest-suffix match, which makes Lookup report Ambiguous for frames that
    /// would otherwise resolve perfectly well.
    /// </remarks>
    private static readonly HashSet<string> SkipDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", "packages",
        ".vs", ".idea", "dist", ".backstory",
    };

    /// <summary>
    /// Keyed on the case-folded filename. Values are project-relative
    /// slash-separated paths in their original on-disk casing, because that casing
    /// is what gets shown to the developer.
    /// </summary>
    private readonly Dictionary<string, List<string>> _byFilename;

    private FileIndex(string root, Dictionary<string, List<string>> byFilename, int fileCount)
    {
        Root = root;
        _byFilename = byFilename;
        FileCount = fileCount;
    }

    /// <summary>The absolute project root the index was built from.</summary>
    public string Root { get; }

    /// <summary>
    /// How many files were indexed. Surfaced in output so a suspiciously small index
    /// is visible rather than silently producing "not in project" for everything.
    /// </summary>
    public int FileCount { get; }

    /// <summary>Walks a project root, indexing every file outside the skip list.</summary>
    public static FileIndex Create(string root)
    {
        var byFilename = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var count = 0;

        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An unreadable subtree is skipped rather than fatal. A project with
                // one permission-denied directory should still analyse.
                continue;
            }

            foreach (var entry in entries)
            {
                if (Directory.Exists(entry))
                {
                    if (!SkipDirectories.Contains(Path.GetFileName(entry)))
                    {
                        pending.Push(entry);
                    }

                    continue;
                }

                var relative = Path.GetRelativePath(root, entry).Replace('\\', '/');
                Add(byFilename, relative);
                count++;
            }
        }

        SortCandidates(byFilename);
        return new FileIndex(root, byFilename, count);
    }

    /// <summary>
    /// Builds an index from a list of project-relative paths instead of by walking a
    /// filesystem.
    /// </summary>
    /// <remarks>
    /// This is the test seam SC-003 depends on. A corpus sample ships a few
    /// kilobytes of path manifest rather than a vendored repository, and the
    /// resulting index answers lookups through the exact code path Create produces -
    /// same class, same Lookup, same tie-breaking refusal.
    /// <para>
    /// Deliberately a second factory rather than an interface. C# makes it tempting
    /// to abstract for testability; a second constructor gives the same
    /// substitutability with no abstraction, which keeps Principle IX intact and
    /// leaves the codebase with zero interfaces of its own.
    /// </para>
    /// </remarks>
    public static FileIndex FromManifest(string root, IEnumerable<string> relativePaths)
    {
        var byFilename = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var count = 0;

        foreach (var path in relativePaths)
        {
            var clean = path.Trim();
            if (clean.Length == 0 || clean.StartsWith('#'))
            {
                continue;
            }

            Add(byFilename, clean.Replace('\\', '/'));
            count++;
        }

        SortCandidates(byFilename);
        return new FileIndex(root, byFilename, count);
    }

    /// <summary>Reads a newline-separated path manifest.</summary>
    /// <remarks>
    /// Blank lines and lines beginning with # are ignored, so a corpus sample can
    /// annotate why a particular decoy path is present.
    /// </remarks>
    public static IReadOnlyList<string> ParseManifest(string contents)
    {
        var paths = new List<string>();

        foreach (var line in contents.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0 && !trimmed.StartsWith('#'))
            {
                paths.Add(trimmed);
            }
        }

        return paths;
    }

    /// <summary>Maps a file reference from a stack trace onto a project file.</summary>
    /// <remarks>
    /// The reference is usually an absolute path recorded on whatever machine
    /// compiled the code, so its leading segments say nothing about this checkout.
    /// Only the trailing segments are stable, so matching uses the longest common
    /// trailing run:
    /// <code>
    /// frame:  C:/build/agent/_work/src/Services/OrderService.cs
    /// local:                       src/Services/OrderService.cs   &lt;- 3 segments
    /// </code>
    /// <para>
    /// Ties are never broken. If two files match equally well the answer is
    /// Ambiguous, because a plausible wrong file is far more damaging than an honest
    /// refusal - it sends the developer, and later the agent, to source that never
    /// ran. This is Principle VII expressed as an algorithm, and it is why FR-013
    /// forbids guessing.
    /// </para>
    /// </remarks>
    public (string Path, LookupOutcome Outcome) Lookup(string reference)
    {
        var segments = Split(reference);
        if (segments.Count == 0)
        {
            return (string.Empty, LookupOutcome.NotFound);
        }

        if (!_byFilename.TryGetValue(segments[^1], out var candidates))
        {
            return (string.Empty, LookupOutcome.NotFound);
        }

        var bestPath = string.Empty;
        var bestScore = 0;
        var tied = 0;

        // candidates is sorted at build time, so this scan is deterministic.
        foreach (var candidate in candidates)
        {
            var score = CommonSuffixLength(Split(candidate), segments);
            if (score > bestScore)
            {
                bestScore = score;
                bestPath = candidate;
                tied = 1;
            }
            else if (score == bestScore)
            {
                tied++;
            }
        }

        return tied > 1
            ? (string.Empty, LookupOutcome.Ambiguous)
            : (bestPath, LookupOutcome.Found);
    }

    private static void Add(Dictionary<string, List<string>> byFilename, string relative)
    {
        var name = relative[(relative.LastIndexOf('/') + 1)..];

        if (!byFilename.TryGetValue(name, out var list))
        {
            list = [];
            byFilename[name] = list;
        }

        list.Add(relative);
    }

    /// <summary>
    /// Orders every candidate list. Determinism is a correctness property here, not
    /// tidiness: directory enumeration order varies between filesystems, and FR-026
    /// requires byte-identical output for identical input.
    /// </summary>
    private static void SortCandidates(Dictionary<string, List<string>> byFilename)
    {
        foreach (var list in byFilename.Values)
        {
            list.Sort(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Normalises a path reference into case-folded segments. Separators vary (a
    /// Windows trace analysed on Linux, or the reverse) and Windows paths are
    /// case-insensitive, so both are normalised away before comparison.
    /// </summary>
    private static List<string> Split(string reference)
    {
        var segments = new List<string>();

        foreach (var part in reference.Replace('\\', '/').Split('/'))
        {
            if (part.Length > 0 && part != ".")
            {
                segments.Add(part.ToLowerInvariant());
            }
        }

        return segments;
    }

    /// <summary>Counts how many trailing segments two paths share.</summary>
    private static int CommonSuffixLength(List<string> a, List<string> b)
    {
        var n = 0;
        while (n < a.Count && n < b.Count && a[^(n + 1)] == b[^(n + 1)])
        {
            n++;
        }

        return n;
    }
}
