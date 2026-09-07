// Package generic extracts path:line references from unrecognised output.
//
// The fallback for every language without a dedicated parser. Deliberately
// shares no interface with parse/dotnet: dispatch is a plain switch in analyze,
// never a registry or plugin table (FR-018, Principle IX).
//
// Layer: Parser tier.
package generic
