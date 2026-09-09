using System.Reflection;

namespace Backstory.Ui;

/// <summary>The front end, served from inside the binary.</summary>
/// <remarks>
/// Assets are looked up in a <b>fixed table of names</b>. The request path is matched
/// against it and never joined to a directory, which is what makes path traversal
/// impossible here rather than merely guarded against — there is no path being built,
/// so there is nothing for <c>../</c> to escape from.
/// <para>
/// Embedded rather than shipped beside the executable, for three reasons: one file to
/// distribute, no chance of the assets and the binary drifting apart, and no directory
/// on disk that another program could write to and have Backstory serve.
/// </para>
/// </remarks>
public static class StaticAssets
{
    private static readonly Assembly Owner = typeof(StaticAssets).Assembly;

    /// <summary>Request path to embedded resource name. The whole servable surface.</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["/"] = "wwwroot/index.html",
        ["/app.css"] = "wwwroot/app.css",
        ["/app.js"] = "wwwroot/app.js",
        ["/input.js"] = "wwwroot/input.js",
        ["/chooser.js"] = "wwwroot/chooser.js",
        ["/run.js"] = "wwwroot/run.js",
        ["/solution.js"] = "wwwroot/solution.js",
        ["/render/text.js"] = "wwwroot/render/text.js",
        ["/render/analysis.js"] = "wwwroot/render/analysis.js",
        ["/render/suspects.js"] = "wwwroot/render/suspects.js",
        ["/render/source.js"] = "wwwroot/render/source.js",
        ["/render/git.js"] = "wwwroot/render/git.js",
        ["/render/diff.js"] = "wwwroot/render/diff.js",
        ["/render/notices.js"] = "wwwroot/render/notices.js",
        ["/render/roots.js"] = "wwwroot/render/roots.js",
        ["/render/openin.js"] = "wwwroot/render/openin.js",
        ["/render/highlight.js"] = "wwwroot/render/highlight.js",
        ["/render/activity.js"] = "wwwroot/render/activity.js",
        ["/render/agent.js"] = "wwwroot/render/agent.js",
    };

    /// <summary>Every path the interface may serve. Used by the tests to check they all exist.</summary>
    public static IReadOnlyCollection<string> Paths => Names.Keys;

    public static bool Has(string path) => Names.ContainsKey(path);

    /// <summary>Reads one asset, or null when the path is not on the table.</summary>
    public static byte[]? Read(string path)
    {
        if (!Names.TryGetValue(path, out var resource))
        {
            return null;
        }

        using var stream = Owner.GetManifestResourceStream(resource);
        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>Content type by extension, from the same fixed set.</summary>
    public static string ContentType(string path) => path switch
    {
        "/" => "text/html; charset=utf-8",
        _ when path.EndsWith(".css", StringComparison.Ordinal) => "text/css; charset=utf-8",
        _ when path.EndsWith(".js", StringComparison.Ordinal) => "text/javascript; charset=utf-8",
        _ when path.EndsWith(".html", StringComparison.Ordinal) => "text/html; charset=utf-8",
        _ => "application/octet-stream",
    };
}
