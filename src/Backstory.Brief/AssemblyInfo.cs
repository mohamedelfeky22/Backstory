using System.Runtime.CompilerServices;

// The adaptive fence is a security property, and its correctness is exactly what the
// tests need to see: that the chosen length always exceeds the longest backtick run in
// the content. Asserting it through Wrap() alone would test the symptom rather than
// the rule.
[assembly: InternalsVisibleTo("Backstory.Tests")]
