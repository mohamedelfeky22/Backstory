using System.Diagnostics;

namespace Backstory.Tests;

/// <summary>
/// A real Git repository in a temp directory, for tests that need one.
/// </summary>
/// <remarks>
/// Git-facing behaviour is tested against real Git rather than a fake. The whole
/// question this week is whether Git behaves as the design assumes — its blame output
/// format, how it attributes uncommitted lines, whether a read command touches the
/// index — and a fake would only confirm what we already believed.
/// <para>
/// This class runs Git directly rather than through <c>GitCommand</c>, because it
/// needs the write commands that <c>GitCommand</c> exists to forbid.
/// </para>
/// </remarks>
public sealed class GitRepositoryFixture : IDisposable
{
    public string Root { get; }

    public bool GitAvailable { get; }

    public GitRepositoryFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "backstory-git-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);

        GitAvailable = TryRun("--version").Ok;
        if (!GitAvailable)
        {
            return;
        }

        Run("init", "-b", "main");

        // Identity and settings are set locally so the test does not depend on, or
        // disturb, whatever the developer has configured globally.
        Run("config", "user.email", "fixture@backstory.test");
        Run("config", "user.name", "Backstory Fixture");
        Run("config", "commit.gpgsign", "false");
        Run("config", "core.autocrlf", "false");
    }

    public void Dispose()
    {
        try
        {
            // Git marks objects read-only, which defeats a plain recursive delete.
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    /// <summary>Writes a file relative to the repository root.</summary>
    public string Write(string relativePath, string contents)
    {
        var full = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, contents);
        return full;
    }

    /// <summary>Stages everything and commits with the given message.</summary>
    public void Commit(string message)
    {
        Run("add", "-A");
        Run("commit", "-m", message, "--no-verify");
    }

    /// <summary>Stages a path without committing, so the staged case can be tested.</summary>
    public void Stage(string relativePath) => Run("add", "--", relativePath);

    /// <summary>Writes a file byte-for-byte, for content no encoding round-trips.</summary>
    public string WriteBytes(string relativePath, byte[] contents)
    {
        var full = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, contents);
        return full;
    }

    /// <summary>
    /// Runs any Git command and reports how it went, without throwing.
    /// </summary>
    /// <remarks>
    /// The escape hatch for edge-case tests, which need to put a repository into
    /// states the tidy helpers above cannot reach: detached HEAD, a stopped rebase, a
    /// shallow clone. Commands that are expected to fail - a rebase that conflicts on
    /// purpose - use this rather than <see cref="Commit"/>, which throws.
    /// </remarks>
    public (bool Ok, string Stdout, string Stderr) Git(params string[] args) => TryRun(args);

    /// <summary>This repository as a URL, so a clone honours --depth.</summary>
    /// <remarks>
    /// Git clones a plain local path by hardlinking objects and ignores the depth
    /// entirely, which would make a "shallow clone" test quietly test a full one.
    /// </remarks>
    public string CloneUrl => new Uri(Root).AbsoluteUri;

    /// <summary>Hashes every file under .git, for proving a run changed nothing.</summary>
    public Dictionary<string, string> SnapshotGitDirectory()
    {
        var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        var gitDir = Path.Combine(Root, ".git");

        foreach (var file in Directory.EnumerateFiles(gitDir, "*", SearchOption.AllDirectories))
        {
            try
            {
                var bytes = File.ReadAllBytes(file);
                snapshot[Path.GetRelativePath(gitDir, file)] =
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            }
            catch (IOException)
            {
                // A file Git holds open is not something this snapshot can read, and
                // not something the tool under test would have written either.
            }
        }

        return snapshot;
    }

    private void Run(params string[] args)
    {
        var result = TryRun(args);
        if (!result.Ok)
        {
            throw new InvalidOperationException(
                $"fixture git {string.Join(' ', args)} failed: {result.Stderr}");
        }
    }

    private (bool Ok, string Stdout, string Stderr) TryRun(params string[] args)
    {
        var start = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return (false, string.Empty, "git could not be started");
            }

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(30_000);
            return (process.ExitCode == 0, stdout, stderr);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            return (false, string.Empty, ex.Message);
        }
    }
}
