namespace Backstory.Tests;

/// <summary>Locates repository assets from the test output directory.</summary>
internal static class TestPaths
{
    /// <summary>The corpus directory, found by walking up from the test binary.</summary>
    internal static string CorpusRoot { get; } = Find("testdata/corpus");

    /// <summary>The repository root, identified by the solution file beside it.</summary>
    internal static string RepositoryRoot { get; } = Path.GetDirectoryName(Find("src"))!;

    private static string Find(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"could not locate {relative} above {AppContext.BaseDirectory}");
    }
}
