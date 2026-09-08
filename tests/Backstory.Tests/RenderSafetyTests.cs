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
