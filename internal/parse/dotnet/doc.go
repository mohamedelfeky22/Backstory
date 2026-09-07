// Package dotnet parses .NET exception output into domain frames.
//
// Pipeline stage 2 for the reference language. Pure: text in, domain out. It
// resolves nothing and opens nothing -- mapping a file reference to a real path
// is the resolver's job.
//
// Deliberately shares no interface with parse/generic. See FR-018.
//
// Layer: Parser tier.
package dotnet
