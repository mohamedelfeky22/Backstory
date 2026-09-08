namespace Backstory.Tests;

/// <summary>
/// A collection whose tests run alone, in parallel with nothing else.
/// </summary>
/// <remarks>
/// For the timing gates only. SC-012 is a wall-clock budget, and the cost it is
/// measuring is almost entirely subprocess creation — which on Windows is tens of
/// milliseconds and roughly doubles when several test classes are spawning Git at
/// once. Run alongside the rest of the suite, the same code measured 1,256 ms alone
/// and over 2,000 ms in company: the assertion was reporting how busy the machine was
/// rather than how fast the product is.
/// <para>
/// Isolation rather than a looser threshold, because a budget that has been widened
/// until it stops failing is no longer a budget.
/// </para>
/// </remarks>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ExclusiveCollection
{
    public const string Name = "exclusive";
}
