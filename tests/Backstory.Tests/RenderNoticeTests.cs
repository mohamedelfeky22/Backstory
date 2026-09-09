using System.Text;
using Backstory.Domain;
using Backstory.Ui;

namespace Backstory.Tests;

/// <summary>Every absence the document can carry has a rendering.</summary>
/// <remarks>
/// Principle VII on screen. An analysis a developer cannot check is one they must trust,
/// and the failure that makes it untrustworthy is silent: a cap fires, content is
/// removed, and the screen shows a shorter list with nothing to say it was cut. The
/// developer concludes their frame did not resolve when in fact it was never looked at.
/// <para>
/// So the assertion is on the <b>enum</b>, not on a document. A new <c>CapKind</c>, a new
/// <c>UnresolvedReason</c> or a new <c>GitAvailability</c> added to the domain and not
/// given a home in the front end would render as nothing at all, and no test that starts
/// from a sample document would ever notice — the sample would not contain the new kind.
/// Starting from the type means the test fails the day the kind is added.
/// </para>
/// </remarks>
public sealed class RenderNoticeTests
{
    private static string Module(string path) =>
        Encoding.UTF8.GetString(StaticAssets.Read(path)!);

    private static IEnumerable<(string Path, string Source)> Modules() =>
        StaticAssets.Paths
            .Where(p => p.EndsWith(".js", StringComparison.Ordinal))
            .Select(p => (p, Module(p)));

    /// <summary>The wire name of an enum member, as the document carries it.</summary>
    private static IEnumerable<string> WireNames<T>() where T : struct, Enum =>
        Enum.GetValues<T>().Select(value =>
        {
            var member = typeof(T).GetField(value.ToString())!;
            var name = member
                .GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonStringEnumMemberNameAttribute), false)
                .Cast<System.Text.Json.Serialization.JsonStringEnumMemberNameAttribute>()
                .SingleOrDefault();

            return name?.Name ?? value.ToString();
        });

    /// <summary>
    /// <b>Every cap has a place on the page.</b>
    /// </summary>
    /// <remarks>
    /// FR-021 and T045: a cap is rendered where the missing content would have been, not
    /// in a footer. The placement table in <c>notices.js</c> is what decides that, so it
    /// is what this test reads — a kind absent from it falls through to the safety net
    /// and appears in the wrong place, which is a bug worth failing for even though it
    /// is not invisible.
    /// </remarks>
    [Fact]
    public void EveryCapKindHasSomewhereToBeRendered()
    {
        var placement = Module("/render/notices.js");

        foreach (var cap in WireNames<CapKind>())
        {
            Assert.True(placement.Contains($"\"{cap}\"", StringComparison.Ordinal),
                $"CapKind {cap} is not placed in notices.js, so it would render in the "
                + "footer the placement table exists to avoid.");
        }
    }

    /// <summary>
    /// <b>Every kind of absence in a solution has a place on screen too.</b>
    /// </summary>
    /// <remarks>
    /// The same rule as the caps above, applied to the result of a run. A
    /// <see cref="SolutionNoticeKind"/> the front end does not place falls through to the
    /// safety net at the bottom of the page — visible, and in the wrong place, which is a
    /// bug worth failing for.
    /// <para>
    /// Placed in <c>solution.js</c> rather than <c>notices.js</c> because these are things
    /// a <i>run</i> did not produce, not caps the analysis hit while reading a repository.
    /// One shared table would put "the agent wrote no explanation" beside "the source
    /// window was too large", and the two belong on different parts of different screens.
    /// </para>
    /// </remarks>
    [Fact]
    public void EverySolutionNoticeKindHasSomewhereToBeRendered()
    {
        var solution = Module("/solution.js");

        foreach (var kind in WireNames<SolutionNoticeKind>())
        {
            Assert.True(solution.Contains($"\"{kind}\"", StringComparison.Ordinal),
                $"SolutionNoticeKind {kind} is not placed in solution.js, so it would render "
                + "at the bottom of the page rather than where the missing content would have been.");
        }
    }

    /// <summary>Every unresolved frame states its reason in words a developer reads.</summary>
    /// <remarks>
    /// A frame with no path and no explanation is the hole Principle VII exists to rule
    /// out. The renderer falls back to the raw wire name for an unknown reason, which is
    /// ugly rather than silent — this test is what keeps it from being needed.
    /// </remarks>
    [Fact]
    public void EveryUnresolvedReasonHasWording()
    {
        var analysis = Module("/render/analysis.js");

        foreach (var reason in WireNames<UnresolvedReason>())
        {
            Assert.True(analysis.Contains(reason + ":", StringComparison.Ordinal),
                $"UnresolvedReason {reason} has no wording in analysis.js, so a frame "
                + "carrying it would show a wire name instead of a sentence.");
        }
    }

    /// <summary>Every ranking signal is named on screen, because a score without its reasons is a guess.</summary>
    /// <remarks>
    /// FR-013 and AC-5. Week 2 built the ranking so this list could be read rather than
    /// trusted; a signal that arrives with no label puts an unexplained number on the
    /// screen, which is the thing the whole design was avoiding.
    /// </remarks>
    [Fact]
    public void EverySignalKindIsLabelled()
    {
        var suspects = Module("/render/suspects.js");

        foreach (var signal in WireNames<SignalKind>())
        {
            Assert.True(suspects.Contains(signal + ":", StringComparison.Ordinal),
                $"SignalKind {signal} has no label in suspects.js.");
        }
    }

    /// <summary>
    /// Git evidence that is missing says why, and never renders as an empty section.
    /// </summary>
    /// <remarks>
    /// A developer who cannot tell "nothing changed" from "we could not look" has been
    /// told nothing. The renderer prints the reason the analysis gave rather than
    /// mapping each availability to its own sentence, so this asserts the branch exists
    /// and that the reason reaches the screen.
    /// </remarks>
    [Fact]
    public void UnavailableGitEvidenceRendersItsReason()
    {
        var git = Module("/render/git.js");

        Assert.Contains("availability", git, StringComparison.Ordinal);
        Assert.Contains("evidence.reason", git, StringComparison.Ordinal);
        Assert.Contains("No git evidence", git, StringComparison.Ordinal);

        // The one value that means "we looked and here is what we found". Every other
        // member of the enum takes the branch that states a reason.
        Assert.Contains("available", WireNames<GitAvailability>());
        Assert.True(WireNames<GitAvailability>().Count() > 1,
            "if there were only one availability the branch above would be dead code.");
    }

    /// <summary>A redaction is a visible chip naming what was withheld (FR-029).</summary>
    /// <remarks>
    /// A redaction the developer cannot see is indistinguishable from text that was never
    /// there, and they would be reading source that does not match what is on disk
    /// without knowing why.
    /// </remarks>
    [Fact]
    public void EveryRedactionKindRendersAsAVisibleChip()
    {
        var text = Module("/render/text.js");

        Assert.Contains("chip-redacted", text, StringComparison.Ordinal);

        // The marker the redactor writes, and the pattern that finds it again. Every
        // kind is spelled the same way, so one pattern covers all of them - asserted
        // here so a kind with an unusual name cannot slip past it.
        foreach (var kind in WireNames<RedactionKind>())
        {
            Assert.Matches("^[a-z_]+$", kind);
        }
    }

    /// <summary>
    /// <b>Every surface that shows captured text shows a redaction as a chip.</b>
    /// </summary>
    /// <remarks>
    /// Source and diffs used to be the exception. The redactor had already run over them,
    /// so nothing leaked — but the marker arrived as characters and was rendered as
    /// characters, which made them the two places on screen where a withheld value did not
    /// look like a withheld value. Principle VII asks for a visible masked chip, and a
    /// developer reading their own source is exactly who needs to see that the line on
    /// screen is not the line on disk.
    /// <para>
    /// Asserted on the import rather than on the output, because the failure to prevent is
    /// a renderer that goes back to putting the text straight through the highlighter.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("/render/source.js")]
    [InlineData("/render/diff.js")]
    [InlineData("/render/git.js")]
    [InlineData("/render/analysis.js")]
    public void EverySurfaceShowingCapturedTextRendersRedactionsAsChips(string path)
    {
        var module = Module(path);

        Assert.True(module.Contains("redactionSegments", StringComparison.Ordinal)
                 || module.Contains("withRedactionChips", StringComparison.Ordinal),
            $"{path} renders captured text without going through the redaction renderer, "
            + "so a withheld value would appear as its raw marker.");
    }

    /// <summary>The splitter lives in one place, so the two spellings cannot drift.</summary>
    /// <remarks>
    /// A second copy of the marker pattern is how one surface ends up showing a chip while
    /// another shows the text — which is the state this replaced.
    /// </remarks>
    [Fact]
    public void TheRedactionPatternIsWrittenOnce()
    {
        // The escaped bracket is the regex itself rather than a mention of the marker:
        // a comment naming "[redacted: api_key]" is prose, and prose is not a second
        // implementation waiting to drift.
        var owners = Modules()
            .Where(m => m.Source.Contains(@"\[redacted: ", StringComparison.Ordinal))
            .Select(m => m.Path)
            .ToList();

        Assert.Equal(["/render/text.js"], owners);
    }

    /// <summary>The count is stated even when it is zero (FR-030).</summary>
    /// <remarks>
    /// "Nothing was redacted" is an answer. Silence is not: it looks identical to a
    /// screen where the count was never computed.
    /// </remarks>
    [Fact]
    public void TheRedactionCountIsStatedIncludingZero()
    {
        var analysis = Module("/render/analysis.js");

        Assert.Contains("Nothing was redacted", analysis, StringComparison.Ordinal);
        Assert.Contains("redaction.count", analysis, StringComparison.Ordinal);
    }

    /// <summary>The placement table is exhaustive, and its safety net still exists.</summary>
    /// <remarks>
    /// The net is what turns "a new kind is invisible" into "a new kind is in the wrong
    /// place". Removing it as dead code — which it looks like, since the test above
    /// keeps the table complete — would restore the failure mode both exist to prevent.
    /// </remarks>
    [Fact]
    public void TheUnplacedSafetyNetIsStillThere()
    {
        var notices = Module("/render/notices.js");

        Assert.Contains("export function unplaced", notices, StringComparison.Ordinal);
        Assert.Contains("unplaced", Module("/render/analysis.js"), StringComparison.Ordinal);
    }
}
