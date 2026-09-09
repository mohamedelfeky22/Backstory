using System.Text;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>The untrusted-content boundary, read a second way.</summary>
/// <remarks>
/// Week 2 established that captured content is data and never instruction, aimed at an
/// agent reading a Markdown brief. A screen adds the second reading: it is also never
/// <b>markup</b>. A stack trace carrying <c>&lt;img src=x onerror=…&gt;</c>, a commit
/// message carrying a script tag, an author name or a file path carrying either — all
/// of it now arrives somewhere that could act on it.
/// <para>
/// These are grep-level assertions over the front-end source, which is a blunt
/// instrument and the right one here. The failure being prevented is not a subtle
/// escaping bug; it is somebody reaching for the convenient thing at four in the
/// afternoon. A test that fails on the word itself is the one that stops that.
/// </para>
/// </remarks>
public sealed class RenderSafetyTests
{
    private static IEnumerable<(string Path, string Source)> Modules() =>
        StaticAssets.Paths
            .Where(p => p.EndsWith(".js", StringComparison.Ordinal))
            .Select(p => (p, Encoding.UTF8.GetString(StaticAssets.Read(p)!)));

    /// <summary>
    /// The rule, asserted on the word.
    /// </summary>
    /// <remarks>
    /// <c>textContent</c> does not parse, so there is no escaping to get wrong and no
    /// allowlist to fall behind. <c>innerHTML</c> parses, and one call is enough to
    /// undo the whole boundary. There is no safe use of it in this codebase, so the
    /// test does not try to distinguish one.
    /// </remarks>
    [Fact]
    public void NoFrontEndModuleUsesInnerHtml()
    {
        var offenders = Modules()
            .Where(m => m.Source.Contains("innerHTML", StringComparison.Ordinal)
                     || m.Source.Contains("outerHTML", StringComparison.Ordinal)
                     || m.Source.Contains("insertAdjacentHTML", StringComparison.Ordinal))
            .Select(m => m.Path)
            .ToList();

        Assert.True(offenders.Count == 0,
            "these modules assign parsed markup: " + string.Join(", ", offenders) +
            ". Captured text is data, never instruction, and never markup. Use textContent.");
    }

    /// <summary>
    /// Nor any of the other ways a string becomes code.
    /// </summary>
    /// <remarks>
    /// The Content-Security-Policy already forbids these in the browser, so this is the
    /// second of two locks. Worth having both: the CSP is a header somebody could
    /// weaken while chasing an unrelated problem, and this test says what the header is
    /// for.
    /// </remarks>
    [Fact]
    public void NoFrontEndModuleEvaluatesAString()
    {
        string[] banned = ["eval(", "new Function(", "document.write", "javascript:"];

        foreach (var (path, source) in Modules())
        {
            foreach (var pattern in banned)
            {
                Assert.False(source.Contains(pattern, StringComparison.Ordinal),
                    $"{path} contains {pattern}, which turns a string into code.");
            }
        }
    }

    /// <summary>
    /// Every renderer goes through the one module that makes text nodes.
    /// </summary>
    /// <remarks>
    /// <c>createElement</c> on its own is fine; it is the assignment afterwards that
    /// matters. This asserts the structure that makes the rule reviewable: renderers
    /// import their node-building from <c>text.js</c> rather than each inventing it,
    /// so a reader checking this guarantee has one file to read.
    /// </remarks>
    [Fact]
    public void EveryRendererBuildsNodesThroughTheOneModule()
    {
        foreach (var (path, source) in Modules().Where(m => m.Path.StartsWith("/render/", StringComparison.Ordinal)))
        {
            if (path is "/render/text.js" or "/render/highlight.js")
            {
                continue;
            }

            Assert.True(source.Contains("from \"./text.js\"", StringComparison.Ordinal),
                $"{path} renders without importing text.js, so it is building nodes its own way.");
        }
    }

    /// <summary>
    /// Agent output is captured text, and the raw toggle does not become an exception.
    /// </summary>
    /// <remarks>
    /// Week 4 adds a return path the earlier weeks did not have: text arriving from a
    /// program that was itself given a brief full of the developer's code. It is not more
    /// trustworthy than a pasted stack trace — an agent can quote a hostile line back, or
    /// print one of its own — and the raw view is where the temptation to "just show what
    /// it wrote" is strongest.
    /// <para>
    /// Both views go through <c>text.js</c>: the rows through
    /// <c>withRedactionChips</c>, so a secret in agent output renders as a chip rather
    /// than a gap, and the raw stream through <c>el</c>, which assigns
    /// <c>textContent</c>.
    /// </para>
    /// </remarks>
    [Fact]
    public void AgentOutputRendersAsTextInBothViews()
    {
        var activity = Encoding.UTF8.GetString(StaticAssets.Read("/render/activity.js")!);

        Assert.Contains("from \"./text.js\"", activity, StringComparison.Ordinal);
        Assert.Contains("withRedactionChips", activity, StringComparison.Ordinal);

        // The raw view builds a node through the same module rather than setting markup.
        Assert.Contains("el(\"pre\", \"activity-raw\", text)", activity, StringComparison.Ordinal);

        var run = Encoding.UTF8.GetString(StaticAssets.Read("/run.js")!);

        Assert.Contains("renderActivity", run, StringComparison.Ordinal);
        Assert.DoesNotContain("textContent = update", run, StringComparison.Ordinal);
    }

    /// <summary>
    /// The solution view renders three untrusted things, and all three go through text.js.
    /// </summary>
    /// <remarks>
    /// The diff came from Git, the explanation came from a program that was handed the
    /// developer's source, and the paths came out of a stack trace. None of them is safer
    /// than a pasted error, and the explanation is the most tempting of the three to drop
    /// straight into the page because it reads like prose written for a person.
    /// </remarks>
    [Fact]
    public void TheSolutionViewRendersEverythingThroughTheOneModule()
    {
        var solution = Encoding.UTF8.GetString(StaticAssets.Read("/solution.js")!);

        Assert.Contains("from \"./render/text.js\"", solution, StringComparison.Ordinal);

        // The explanation and the changed path both carry redaction chips, so a secret in
        // either renders as a visible marker rather than as a gap (FR-029).
        Assert.Contains("withRedactionChips(solution.explanation", solution, StringComparison.Ordinal);
        Assert.Contains("withRedactionChips(file.path", solution, StringComparison.Ordinal);

        // The diff goes through the renderer the analysis view already uses, rather than
        // being pasted in as text with markup in it.
        Assert.Contains("renderDiff(file.diff)", solution, StringComparison.Ordinal);
    }

    /// <summary>
    /// The highlighter emits nodes, not a string of spans.
    /// </summary>
    /// <remarks>
    /// This is the module most likely to be rewritten as string concatenation, because
    /// that is how nearly every syntax highlighter on the internet works — and it would
    /// mean the one file that renders untrusted source was the one building markup.
    /// </remarks>
    [Fact]
    public void TheHighlighterEmitsNodesRatherThanMarkup()
    {
        var source = Encoding.UTF8.GetString(StaticAssets.Read("/render/highlight.js")!);

        Assert.Contains("createDocumentFragment", source, StringComparison.Ordinal);
        Assert.Contains("textContent", source, StringComparison.Ordinal);
        Assert.DoesNotContain("<span", source, StringComparison.Ordinal);
    }

    /// <summary>
    /// The redaction chip renderer splits on the marker and never on markup.
    /// </summary>
    [Fact]
    public void RedactionChipsAreBuiltFromTextNodes()
    {
        var source = Encoding.UTF8.GetString(StaticAssets.Read("/render/text.js")!);

        Assert.Contains("createTextNode", source, StringComparison.Ordinal);
        Assert.Contains("textContent", source, StringComparison.Ordinal);
    }
}
