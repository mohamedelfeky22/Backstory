using Backstory.Domain;

namespace Backstory.Resolution;

/// <summary>
/// Maps parsed frames onto real files, or records why they could not be
/// (FR-010, FR-011, FR-012, FR-013).
/// </summary>
public static class FrameResolver
{
    /// <summary>
    /// Resolves every frame. Each one leaves with exactly one of ResolvedPath and
    /// UnresolvedReason set: nothing is dropped, and nothing is resolved without an
    /// account of how.
    /// </summary>
    public static IReadOnlyList<Frame> Resolve(FileIndex index, IReadOnlyList<Frame> frames)
    {
        var resolved = new List<Frame>(frames.Count);

        foreach (var frame in frames)
        {
            resolved.Add(ResolveOne(index, frame));
        }

        return resolved;
    }

    private static Frame ResolveOne(FileIndex index, Frame frame)
    {
        if (frame.FileRef is null)
        {
            // No path in the trace at all - typically a build with no debug symbols.
            // The frame still exists and is still reported.
            return frame.AsUnresolved(UnresolvedReason.NoFileInfo);
        }

        var (relative, outcome) = index.Lookup(frame.FileRef);

        return outcome switch
        {
            LookupOutcome.Found => frame.AsResolved(
                Path.Combine(index.Root, relative.Replace('/', Path.DirectorySeparatorChar))),

            // Several project files matched equally well. Refusing to choose is the
            // point: a plausible wrong file would send the developer, and later the
            // agent, to source that never ran.
            LookupOutcome.Ambiguous => frame.AsUnresolved(UnresolvedReason.Ambiguous),

            _ => frame.AsUnresolved(UnresolvedReason.NotInProject),
        };
    }
}
