using System.Net;
using System.Text;

namespace Backstory.Ui;

/// <summary>Reads a request body, bounded.</summary>
/// <remarks>
/// Bounded because the body is a paste, and a paste is whatever was in someone's
/// clipboard — a container log, a heap dump, a file dragged in by mistake. The cap
/// here is generous compared with the input cap the capture stage already applies; it
/// exists to stop the host reading gigabytes into memory before the stage that would
/// have truncated it ever runs.
/// </remarks>
internal static class RequestBody
{
    /// <summary>Comfortably larger than any real paste, small enough to hold.</summary>
    internal const int MaxBytes = 16 * 1024 * 1024;

    /// <summary>Reads the body as text, or null when it exceeds the cap.</summary>
    internal static string? Read(HttpListenerRequest request)
    {
        if (request.ContentLength64 > MaxBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];

        int read;
        while ((read = request.InputStream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
