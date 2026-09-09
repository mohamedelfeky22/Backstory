using System.Text;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>The editor link, and the root offer that does not take itself up.</summary>
/// <remarks>
/// Two developer-experience features that both sit on constitutional lines, so both are
/// asserted rather than reviewed.
/// <para>
/// The link is permitted by the same reasoning as research R2: Backstory renders it, the
/// browser asks, the operating system launches the editor, and Backstory starts no
/// process. That is why R2 has the host print its URL instead of opening a browser. If
/// this ever becomes a spawn from the host it needs an amendment to Principle VI, and
/// <see cref="TheHostStillStartsNoProcess"/> is what would notice.
/// </para>
/// <para>
/// The root offer is the harder one. The path it shows comes from pasted text, and
/// switching to it would be captured text choosing what Backstory indexes and reads —
/// Principle VIII, which is non-negotiable. So it opens the chooser and stops.
/// </para>
/// </remarks>
public sealed class EditorLinkTests
{
    private static string Module(string path) =>
        Encoding.UTF8.GetString(StaticAssets.Read(path)!);

    /// <summary>
    /// <b>The scheme is a literal, so a path can never become one.</b>
    /// </summary>
    /// <remarks>
    /// The href is built as `SCHEME + path`, which means whatever the path contains lands
    /// after a fixed prefix and cannot introduce `javascript:`. That is safety by
    /// construction rather than by filtering, and it is the property worth pinning: a
    /// refactor that composed the scheme from data would look tidier and be a hole.
    /// </remarks>
    [Fact]
    public void TheEditorSchemeIsAFixedLiteral()
    {
        var module = Module("/render/openin.js");

        Assert.Contains("const SCHEME = \"vscode://file/\";", module, StringComparison.Ordinal);
        Assert.Contains("link.href = SCHEME +", module, StringComparison.Ordinal);

        // The href is never assigned anything that does not begin with the constant.
        // RenderSafetyTests already bans the script-URL scheme by name across every
        // module - including, as it turned out, in a comment explaining why it was
        // unreachable, which is the test being exactly as blunt as it was built to be.
        foreach (var line in module.Split('\n').Where(l => l.Contains(".href", StringComparison.Ordinal)))
        {
            Assert.Contains("SCHEME +", line, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A link is only ever built from a resolved path.
    /// </summary>
    /// <remarks>
    /// <c>resolved_path</c> came from the project's own file index — a file found on disk
    /// inside the chosen root. <c>file_ref</c> is whatever the paste said, and putting
    /// that in a link would let a stack trace from a bug report choose what the
    /// developer's editor opens.
    /// </remarks>
    [Fact]
    public void OnlyResolvedPathsBecomeLinks()
    {
        foreach (var path in new[] { "/render/analysis.js", "/render/suspects.js" })
        {
            var module = Module(path);

            if (!module.Contains("openInEditor", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.DoesNotContain("openInEditor(frame.file_ref", module, StringComparison.Ordinal);
            Assert.DoesNotContain("openInEditor(suspect.file_ref", module, StringComparison.Ordinal);
        }

        var analysis = Module("/render/analysis.js");

        // In the resolved branch, which is the branch that has a path on disk.
        Assert.Contains("openInEditor(frame.resolved_path", analysis, StringComparison.Ordinal);
    }

    /// <summary>Backslashes and drive letters survive into a URI an editor resolves.</summary>
    /// <remarks>
    /// <c>encodeURIComponent</c> would escape the colon and the slashes and produce a path
    /// no editor opens; <c>encodeURI</c> leaves both and escapes the space. The two
    /// characters it leaves that a URI cannot carry are handled after it.
    /// </remarks>
    [Fact]
    public void TheLinkEncodesAPathWithoutDestroyingIt()
    {
        var module = Module("/render/openin.js");

        Assert.Contains("encodeURI(", module, StringComparison.Ordinal);
        Assert.DoesNotContain("encodeURIComponent(", module, StringComparison.Ordinal);
        Assert.Contains("replace(/\\\\/g, \"/\")", module, StringComparison.Ordinal);
        Assert.Contains("%23", module, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>The root offer opens the chooser. It does not switch.</b>
    /// </summary>
    /// <remarks>
    /// This is the assertion that keeps Principle VIII intact against a very reasonable
    /// request for one click. `ProjectDetector.Detect` accepts any readable directory — it
    /// validates that a path exists and can be listed, not that it looks like anybody's
    /// code — so a switch driven by a path out of pasted text would let that text point
    /// Backstory at a directory to be indexed, read onto the screen, and carried into a
    /// brief.
    /// </remarks>
    [Fact]
    public void TheRootOfferDoesNotSwitchProjectsByItself()
    {
        var roots = Module("/render/roots.js");

        // It reads the document and calls back. It never posts a project.
        Assert.DoesNotContain("/api/projects", roots, StringComparison.Ordinal);
        Assert.DoesNotContain("method: \"POST\"", roots, StringComparison.Ordinal);

        // And it says so on screen, because the developer is the one deciding.
        Assert.Contains("will not switch to it on its", roots, StringComparison.Ordinal);
    }

    /// <summary>The offer only appears when nothing resolved.</summary>
    /// <remarks>
    /// A trace that half-resolves is a developer looking at the right project with some
    /// framework frames in it. Suggesting a switch there would be wrong as well as loud.
    /// </remarks>
    [Fact]
    public void TheRootOfferIsSilentWhenAnythingResolved()
    {
        var roots = Module("/render/roots.js");

        Assert.Contains("result.resolved_count > 0", roots, StringComparison.Ordinal);
        Assert.Contains("return null", roots, StringComparison.Ordinal);
    }

    /// <summary>Only frames that failed *because they are elsewhere* suggest a root.</summary>
    /// <remarks>
    /// A frame carrying no file at all, or one that matched two files ambiguously, says
    /// nothing about where the project is and must not drag the suggestion sideways.
    /// </remarks>
    [Fact]
    public void OnlyNotInProjectFramesSuggestARoot()
    {
        var roots = Module("/render/roots.js");

        Assert.Contains("not_in_project", roots, StringComparison.Ordinal);
        Assert.DoesNotContain("no_file_info", roots, StringComparison.Ordinal);
        Assert.DoesNotContain("ambiguous", roots, StringComparison.Ordinal);
    }

    /// <summary>Principle VI: the host launches nothing of its own.</summary>
    /// <remarks>
    /// The whole justification for the editor link is that the browser and the operating
    /// system do the launching. The temptation this guards against — "just shell out to
    /// code.exe" — is nearest here.
    /// <para>
    /// <b>Re-aimed in Week 4, because its premise changed.</b> The host now does cause one
    /// process to start: the configured agent, which is the execution Principle V names.
    /// So the assertion is no longer "nothing starts" but the sharper thing that is still
    /// true — the interface never touches <c>System.Diagnostics</c> itself, and the single
    /// way it can cause an execution is by asking <c>Backstory.Agent</c> to run the profile
    /// the developer configured. A direct spawn here would still be a build error under
    /// <c>BannedSymbols.Ui.txt</c>; this says why that matters at this particular spot.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheHostStartsNothingOfItsOwn()
    {
        var ui = Directory.EnumerateFiles(
            Path.Combine(TestPaths.RepositoryRoot, "src", "Backstory.Ui"), "*.cs", SearchOption.AllDirectories);

        foreach (var file in ui.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var source = File.ReadAllText(file);

            Assert.False(source.Contains("System.Diagnostics", StringComparison.Ordinal),
                $"{Path.GetFileName(file)} reaches for the process API. The interface asks "
                + "Backstory.Agent to run the configured profile; it starts nothing itself.");

            // The one permitted execution is the configured agent, and it is reached
            // through exactly one call. Anything else launching from the host — an editor,
            // a browser, a build — is the thing Principle VI rules out.
            foreach (var line in source.Split('\n').Where(l => l.Contains("Process.Start", StringComparison.Ordinal)))
            {
                Assert.True(line.Contains("AgentProcess.Start", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} starts something other than the configured agent: {line.Trim()}");
            }
        }
    }

    /// <summary>Both new modules are served, and go through the one text module.</summary>
    [Fact]
    public void TheNewModulesAreEmbeddedAndSafe()
    {
        foreach (var path in new[] { "/render/roots.js", "/render/openin.js" })
        {
            var body = StaticAssets.Read(path);
            Assert.True(body is { Length: > 0 }, $"{path} is not embedded.");
        }

        // roots.js renders captured text (a path out of the paste), so it builds nodes the
        // one way everything else does.
        Assert.Contains("from \"./text.js\"", Module("/render/roots.js"), StringComparison.Ordinal);
    }
}
