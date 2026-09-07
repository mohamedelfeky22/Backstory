// Package source reads windows of source code around resolved frames.
//
// Pipeline stage 4. Handles byte-order marks, invalid UTF-8, end-of-file
// clamping and a file size cap. Reads only: this package never writes.
//
// Layer: Resolver tier.
package source
