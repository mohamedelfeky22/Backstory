// Package project validates a project root and detects what kind of project it is.
//
// Runs before the pipeline. Git presence is detected by looking for .git on
// disk -- never by executing git, which Principle VI forbids.
//
// Layer: Resolver tier.
package project
