namespace Backstory.Cli;

/// <summary>Reads the captured output from a file or from standard input.</summary>
/// <remarks>
/// The only place in the program that reads captured input. The caps that bound it
/// live in Backstory.Parsing rather than here, so every future entrypoint - the
/// desktop app included - inherits them instead of having to remember to reapply
/// them.
/// </remarks>
internal static class InputReader
{
    /// <summary>Returns the captured text, or null when nothing was supplied.</summary>
    internal static string? TryRead(string? path)
    {
        if (!string.IsNullOrEmpty(path))
        {
            return File.ReadAllText(path);
        }

        if (Console.IsInputRedirected)
        {
            var text = Console.In.ReadToEnd();
            return text.Length == 0 ? null : text;
        }

        // Nothing piped in and no file named. Blocking on an interactive terminal
        // would look like a hang.
        return null;
    }
}
