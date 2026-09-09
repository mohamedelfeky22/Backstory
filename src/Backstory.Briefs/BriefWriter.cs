using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Backstory.Briefs;

/// <summary>Writes a brief to the project's Backstory directory.</summary>
/// <remarks>
/// The one place a brief reaches the disk, and one of the three projects permitted to write
/// a file at all. The guard below is why that permission is safe to grant: a compile-time
/// ban can stop a project calling <c>File.WriteAllText</c>; it cannot tell one directory
/// from another. Writes are limited to <c>.backstory/</c> and the case store, and only a
/// runtime check can enforce that.
/// </remarks>
public static class BriefWriter
{
    private const string BackstoryDirectory = ".backstory";

    /// <summary>Writes the brief and returns its absolute path.</summary>
    /// <exception cref="InvalidOperationException">
    /// The resolved target escaped <c>.backstory/</c>.
    /// </exception>
    public static string Write(string projectRoot, string caseId, string markdown)
    {
        var root = Path.GetFullPath(projectRoot);
        var briefs = Path.Combine(root, BackstoryDirectory, "briefs");
        var target = Path.GetFullPath(Path.Combine(briefs, caseId + ".md"));

        Guard(root, target);

        Directory.CreateDirectory(briefs);
        File.WriteAllText(target, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        return target;
    }

    /// <summary>
    /// Refuses any target outside the project's <c>.backstory/</c> directory.
    /// </summary>
    /// <remarks>
    /// The case identifier is derived from captured text, so it is untrusted input
    /// like any other. A traversal in it would otherwise write outside the one
    /// directory Backstory is allowed to touch — and this program's entire claim on a
    /// developer's trust is that it does not write to their files.
    /// </remarks>
    private static void Guard(string projectRoot, string target)
    {
        var permitted = Path.GetFullPath(Path.Combine(projectRoot, BackstoryDirectory))
                        + Path.DirectorySeparatorChar;

        if (!target.StartsWith(permitted, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"refusing to write outside {BackstoryDirectory}/: {target}. "
                + "Backstory writes only to its own directory and the case store (FR-036).");
        }
    }

    /// <summary>
    /// A stable identifier for a case, derived from its content.
    /// </summary>
    /// <remarks>
    /// Content-derived rather than random or time-based, so re-analysing the same
    /// error overwrites its own brief instead of littering the directory with
    /// near-identical files. It also keeps the output deterministic, which a
    /// timestamp or a GUID would not.
    /// </remarks>
    public static string CaseId(string signature)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(signature));
        return Convert.ToHexString(hash)[..12].ToLower(CultureInfo.InvariantCulture);
    }
}
