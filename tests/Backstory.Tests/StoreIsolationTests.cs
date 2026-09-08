namespace Backstory.Tests;

/// <summary>No test writes to the developer's own case store.</summary>
/// <remarks>
/// <c>AnalysisOptions.IncludeMemory</c> defaults to <b>true</b> and <c>StorePath</c>
/// defaults to <b>null</b>, and null means the one store per user in the developer's
/// home directory. So an <c>AnalysisOptions</c> constructed in a test without saying
/// otherwise records a case against the machine it is running on — and the failure is
/// invisible, because the test passes.
/// <para>
/// It already happened. The real store on this machine carries rows for a dozen
/// <c>backstory-tests-*</c> and <c>backstory-json-*</c> temp directories that stopped
/// existing the moment their test finished, each stamped with the fixed test clock.
/// They came from before <c>StorePath</c> was threaded through the suite, and nothing
/// noticed for two weeks.
/// </para>
/// <para>
/// Asserted on the source text rather than by watching the file, because the failure to
/// prevent is somebody adding the twentieth <c>AnalysisOptions</c> and not thinking
/// about the store at all. A grep-level test fails on the omission itself, at the line
/// where it was made.
/// </para>
/// </remarks>
public sealed class StoreIsolationTests
{
    [Fact]
    public void NoTestRunsAnAnalysisAgainstTheDefaultStore()
    {
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(
            Path.Combine(TestPaths.RepositoryRoot, "tests"), "*.cs", SearchOption.AllDirectories))
        {
            // Skip build output, which contains generated copies of nothing relevant.
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);

            // This file names the marker in order to search for it, and would otherwise
            // report itself.
            if (name == "StoreIsolationTests.cs")
            {
                continue;
            }

            foreach (var options in Blocks(text, "new AnalysisOptions"))
            {
                // Either it says where the store is, or it says not to use one at all.
                var isolated = options.Contains("StorePath", StringComparison.Ordinal)
                            || options.Contains("IncludeMemory = false", StringComparison.Ordinal);

                if (!isolated)
                {
                    offenders.Add(name);
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "these tests run an analysis against the developer's real case store: "
            + string.Join(", ", offenders.Distinct())
            + ". Set StorePath to a temp file, or IncludeMemory = false.");
    }

    /// <summary>Each object initialiser following the marker, up to its closing brace.</summary>
    private static IEnumerable<string> Blocks(string text, string marker)
    {
        var at = 0;

        while ((at = text.IndexOf(marker, at, StringComparison.Ordinal)) >= 0)
        {
            var open = text.IndexOf('{', at);
            var close = open >= 0 ? text.IndexOf('}', open) : -1;

            // No initialiser at all — `new AnalysisOptions()` with nothing set is the
            // worst case of the two, so it counts as a block with no StorePath in it.
            yield return close > open ? text[open..close] : string.Empty;

            at += marker.Length;
        }
    }
}
