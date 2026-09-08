using System.Text;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>The front end ships inside the binary, and refers to nothing outside it.</summary>
/// <remarks>
/// Two failures are being guarded against, and neither would announce itself. An asset
/// that is listed but not embedded produces a blank screen at run time rather than a
/// build error, because the table and the resources are wired separately. And a
/// stylesheet or a script that reaches for a CDN turns an application that "makes no
/// network request" into one that does, on a machine holding a developer's real work.
/// </remarks>
public sealed class UiAssetTests
{
    [Fact]
    public void EveryListedAssetIsActuallyEmbedded()
    {
        foreach (var path in StaticAssets.Paths)
        {
            var body = StaticAssets.Read(path);

            Assert.True(body is { Length: > 0 },
                $"{path} is on the asset table but is not embedded, so it would serve a blank page.");
        }
    }

    /// <summary>Nothing on the table can be reached by inventing a path.</summary>
    /// <remarks>
    /// Traversal is impossible here by construction rather than by filtering — the
    /// request path is a key in a fixed table and is never joined to a directory, so
    /// there is no path being built for <c>../</c> to escape from. This asserts the
    /// construction has not been replaced by something that looks equivalent.
    /// </remarks>
    [Theory]
    [InlineData("/../Backstory.Ui.dll")]
    [InlineData("/../../appsettings.json")]
    [InlineData("/render/../../../etc/passwd")]
    [InlineData("/app.js/../../secret")]
    [InlineData("//app.js")]
    [InlineData("/APP.JS")]
    public void NoInventedPathServesAnything(string path)
    {
        Assert.False(StaticAssets.Has(path));
        Assert.Null(StaticAssets.Read(path));
    }

    /// <summary>
    /// FR-031, checked in the assets themselves rather than only at the socket.
    /// </summary>
    /// <remarks>
    /// The ban lists stop the .NET side dialling out. Nothing stops a stylesheet
    /// carrying a font URL or a script carrying a CDN import, and either would make
    /// AC-14 false the first time a browser rendered the page — a failure that a
    /// packet capture would find and a code review would not.
    /// </remarks>
    [Fact]
    public void NoAssetReferencesAnotherOrigin()
    {
        string[] offsite = ["http://", "https://", "//cdn", "//unpkg", "//fonts."];

        foreach (var path in StaticAssets.Paths)
        {
            var text = Encoding.UTF8.GetString(StaticAssets.Read(path)!);

            foreach (var marker in offsite)
            {
                // A URL inside a comment is still a URL somebody will paste into a
                // src attribute one day, so this does not carve out comments.
                Assert.False(text.Contains(marker, StringComparison.OrdinalIgnoreCase),
                    $"{path} references {marker}. The interface must load nothing from another origin.");
            }
        }
    }

    /// <summary>The shell carries the session token, and nothing else does.</summary>
    [Fact]
    public void OnlyTheShellCarriesTheSessionPlaceholder()
    {
        foreach (var path in StaticAssets.Paths)
        {
            var text = Encoding.UTF8.GetString(StaticAssets.Read(path)!);
            var carries = text.Contains("{{session}}", StringComparison.Ordinal);

            Assert.True(carries == (path == "/"),
                $"{path} {(carries ? "carries" : "does not carry")} the session placeholder.");
        }
    }

    /// <summary>
    /// The Content-Security-Policy forbids inline execution, so an inline script would
    /// silently not run.
    /// </summary>
    [Fact]
    public void TheShellHasNoInlineScript()
    {
        var html = Encoding.UTF8.GetString(StaticAssets.Read("/")!);

        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick=", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("src=\"/app.js\"", html, StringComparison.Ordinal);
    }

    /// <summary>Every module the front end imports is on the table.</summary>
    /// <remarks>
    /// An import of a file nobody embedded is a screen that renders nothing, with an
    /// error only in the browser console — which no test run would ever look at.
    /// </remarks>
    [Fact]
    public void EveryImportResolvesToAServedAsset()
    {
        foreach (var path in StaticAssets.Paths.Where(p => p.EndsWith(".js", StringComparison.Ordinal)))
        {
            var text = Encoding.UTF8.GetString(StaticAssets.Read(path)!);

            foreach (var import in Imports(text))
            {
                var resolved = Resolve(path, import);

                Assert.True(StaticAssets.Has(resolved),
                    $"{path} imports {import}, which resolves to {resolved} and is not served.");
            }
        }
    }

    /// <summary>
    /// No modal dialog anywhere in the main flow (FR-035).
    /// </summary>
    /// <remarks>
    /// Build Spec Section 7 rules them out for a reason that is easy to lose: a modal
    /// takes the screen away from the thing the developer is reading, in the middle of
    /// an incident, to ask a question the product could have answered itself. A folder
    /// that cannot be used says so on the chooser (FR-005); a failed analysis says so
    /// where the analysis would have been.
    /// <para>
    /// <c>alert</c>, <c>confirm</c> and <c>prompt</c> are worse than a styled modal:
    /// they block the page thread entirely.
    /// </para>
    /// </remarks>
    [Fact]
    public void NothingInTheInterfaceOpensAModal()
    {
        string[] modal = ["showModal(", "<dialog", "window.alert", "window.confirm", "window.prompt"];

        foreach (var path in StaticAssets.Paths)
        {
            var text = Encoding.UTF8.GetString(StaticAssets.Read(path)!);

            foreach (var pattern in modal)
            {
                Assert.False(text.Contains(pattern, StringComparison.OrdinalIgnoreCase),
                    $"{path} contains {pattern}. FR-035: no modal dialogs in the main flow.");
            }
        }
    }

    /// <summary>
    /// The analysis is one scrollable page, never tabs (FR-011, SC-013).
    /// </summary>
    /// <remarks>
    /// Tabs hide the connections the developer needs to see. The failing line and the
    /// diff that touches it are the same fact told twice, and putting them behind
    /// different tabs means nobody ever sees them together — which is the moment
    /// Section 3.3 calls the demo.
    /// </remarks>
    [Fact]
    public void TheAnalysisIsOnePageRatherThanTabs()
    {
        var analysis = Encoding.UTF8.GetString(StaticAssets.Read("/render/analysis.js")!);

        Assert.DoesNotContain("role=\"tab", analysis, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tabpanel", analysis, StringComparison.OrdinalIgnoreCase);

        // Everything the document carries is appended to one node, in a fixed order.
        Assert.Contains("page.appendChild", analysis, StringComparison.Ordinal);
    }

    /// <summary>The privacy indicator is on the shell, so it is visible at all times (FR-028).</summary>
    /// <remarks>
    /// On the chrome rather than inside a screen: an indicator that disappears when the
    /// analysis is rendering is absent at exactly the moment a developer is wondering
    /// what just happened to their stack trace.
    /// </remarks>
    [Fact]
    public void ThePrivacyIndicatorIsAlwaysOnScreen()
    {
        var html = Encoding.UTF8.GetString(StaticAssets.Read("/")!);

        Assert.Contains("Local only", html, StringComparison.Ordinal);

        // Outside <main>, which is the element the screens replace.
        var indicator = html.IndexOf("Local only", StringComparison.Ordinal);
        var main = html.IndexOf("<main", StringComparison.Ordinal);

        Assert.True(indicator < main,
            "the privacy indicator is inside the screen area, so it vanishes when a screen renders.");
    }

    private static IEnumerable<string> Imports(string source)
    {
        foreach (var line in source.Split('\n'))
        {
            var from = line.IndexOf("\"./", StringComparison.Ordinal);
            if (from < 0)
            {
                continue;
            }

            var end = line.IndexOf('"', from + 1);
            if (end > from)
            {
                yield return line[(from + 1)..end];
            }
        }
    }

    private static string Resolve(string fromPath, string import)
    {
        var directory = fromPath[..(fromPath.LastIndexOf('/') + 1)];
        var combined = directory + import[2..];

        // "./x.js" from "/render/a.js" is "/render/x.js"; "../x.js" would climb, and
        // the front end does not use it — an assertion rather than an implementation.
        Assert.DoesNotContain("..", import, StringComparison.Ordinal);

        return combined;
    }
}
