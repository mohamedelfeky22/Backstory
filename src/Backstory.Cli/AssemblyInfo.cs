using System.Runtime.CompilerServices;

// The redaction guarantee (Principle VIII: no bypass exists) is a property of the
// command surface, so the test suite asserts it against CommandLineOptions directly.
[assembly: InternalsVisibleTo("Backstory.Tests")]
