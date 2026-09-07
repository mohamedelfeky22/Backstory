// Package index builds and queries the project file index.
//
// The technical core of the feature. One directory walk produces a case-folded
// filename map; lookups match by longest trailing path segment, which is what
// lets a trace recorded on a build agent resolve against a local checkout.
//
// Ties are never broken. Two files matching equally well yields an ambiguity
// signal, because a confidently wrong file is worse than an honest refusal.
//
// Layer: Resolver tier.
package index
