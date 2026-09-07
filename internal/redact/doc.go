// Package redact masks secrets before anything is displayed.
//
// Principle VIII requires masking before any display, and Principle VII requires
// it to be visible rather than silent: values are replaced by typed markers such
// as [redacted: jwt] and counted. There is no way to disable this.
//
// Layer: Resolver tier.
package redact
