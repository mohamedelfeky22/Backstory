using System.Text;

namespace Backstory.Ui.Handlers;

/// <summary>`GET /api/browse` — the folder chooser.</summary>
/// <remarks>
/// This endpoint exists because a browser cannot hand a page an absolute filesystem
/// path. A file input gives a name and a sandboxed handle, and FR-001 needs a project
/// root — so the part of Backstory that already has filesystem access does the
/// choosing.
/// <para>
/// <b>It lists directory names from anywhere on the machine, and that is deliberate:</b>
/// a developer's project can be anywhere. Which is exactly why it lists names and
/// nothing else — no file contents, no sizes, no hidden entries — and why
/// <see cref="RequestGuard"/> exists at all. The bound is what it will report, not
/// where it will look.
/// </para>
/// </remarks>
public sealed class BrowseHandler
{
    /// <summary>Enough to choose from, few enough that a huge directory cannot stall the screen.</summary>
    /// <remarks>
    /// Public so the test that fills a directory past it can name the bound rather than
    /// restate the number. A cap restated in a test is a cap that quietly stops matching
    /// the one the code applies.
    /// </remarks>
    public const int MaxEntries = 500;

    /// <param name="requested">The `path` query value; absent means "show the drives".</param>
    public HandlerResponse List(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return Roots();
        }

        string full;

        try
        {
            full = Path.GetFullPath(requested);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return HandlerResponse.Error(400, "that is not a usable path.");
        }

        if (!Directory.Exists(full))
        {
            return HandlerResponse.Error(404, "there is no folder there.");
        }

        try
        {
            return HandlerResponse.Json(200, Listing(full));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder the developer cannot read is an ordinary situation — a system
            // directory, a network share that went away — and not a reason to fail the
            // request they are in the middle of.
            return HandlerResponse.Error(403, "that folder cannot be read.");
        }
    }

    private static string Listing(string full)
    {
        var body = new StringBuilder("{\"path\":").Append(JsonText.Escape(full));

        var parent = Directory.GetParent(full)?.FullName;
        body.Append(",\"parent\":").Append(JsonText.Escape(parent)).Append(",\"entries\":[");

        var first = true;
        var shown = 0;

        foreach (var directory in Directory.EnumerateDirectories(full).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (shown++ >= MaxEntries)
            {
                break;
            }

            if (!first)
            {
                body.Append(',');
            }

            first = false;

            body.Append("{\"name\":").Append(JsonText.Escape(Path.GetFileName(directory)))
                .Append(",\"path\":").Append(JsonText.Escape(directory))
                .Append(",\"looks_like_project\":").Append(LooksLikeProject(directory) ? "true" : "false")
                .Append('}');
        }

        return body.Append("],\"truncated\":").Append(shown > MaxEntries ? "true" : "false").Append('}').ToString();
    }

    /// <summary>
    /// A hint for the chooser, never a filter.
    /// </summary>
    /// <remarks>
    /// Any directory can be chosen; this only decides which ones are worth pointing at
    /// first. Filtering would be worse than useless the moment somebody's project does
    /// not look like the shapes listed here.
    /// </remarks>
    private static bool LooksLikeProject(string directory)
    {
        try
        {
            return Directory.Exists(Path.Combine(directory, ".git"))
                || Directory.EnumerateFiles(directory, "*.sln*").Any()
                || Directory.EnumerateFiles(directory, "*.csproj").Any()
                || File.Exists(Path.Combine(directory, "package.json"))
                || File.Exists(Path.Combine(directory, "pyproject.toml"))
                || File.Exists(Path.Combine(directory, "go.mod"))
                || File.Exists(Path.Combine(directory, "Cargo.toml"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static HandlerResponse Roots()
    {
        var body = new StringBuilder("{\"path\":null,\"parent\":null,\"entries\":[");
        var first = true;

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady)
            {
                continue;
            }

            if (!first)
            {
                body.Append(',');
            }

            first = false;

            body.Append("{\"name\":").Append(JsonText.Escape(drive.Name))
                .Append(",\"path\":").Append(JsonText.Escape(drive.RootDirectory.FullName))
                .Append(",\"looks_like_project\":false}");
        }

        return HandlerResponse.Json(200, body.Append("],\"truncated\":false}").ToString());
    }
}
