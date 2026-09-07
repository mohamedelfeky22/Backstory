// Package model holds the domain types and their invariants.
//
// It is the innermost layer: it imports no other package in this repository and
// performs no I/O. Every other package depends on it; it depends on nothing.
//
// The central invariant lives on Frame: ResolvedPath and UnresolvedReason are
// mutually exclusive and jointly exhaustive. A frame is never silently dropped,
// and never resolved without an explanation available for why.
//
// Layer: Domain layer.
package model
