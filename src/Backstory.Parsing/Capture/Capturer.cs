using Backstory.Domain;

namespace Backstory.Parsing.Capture;

/// <summary>Bounds, sanitises and classifies raw captured bytes.</summary>
/// <remarks>
/// The whole public surface of capture, and a pure function: no file access, no
/// standard input, no clock. The CLI reads the bytes and hands them here.
/// </remarks>
public static class Capturer
{
    public static CapturedOutput Capture(string raw)
    {
        var (capped, notices) = InputCaps.Apply(raw);
        var cleaned = Sanitizer.Clean(capped);

        return new CapturedOutput
        {
            Raw = capped,
            Cleaned = cleaned,
            Kind = Classifier.Classify(cleaned),
            CapsApplied = notices,
        };
    }
}
