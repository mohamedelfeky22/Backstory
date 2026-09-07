// Package capture turns raw captured bytes into a classified CapturedOutput.
//
// Pipeline stage 1. Pure: cmd/ reads the bytes, capture transforms them. This
// package must never touch the filesystem, because the FR-027 input caps are a
// Principle VIII security control and have to apply on every entrypoint --
// including the desktop app that arrives in Week 3, not just the CLI.
//
// Layer: Parser tier.
package capture
