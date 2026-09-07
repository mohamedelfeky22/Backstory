// Package analyze composes the pipeline stages into a single analysis.
//
// detect -> capture -> classify -> parse -> resolve -> read -> redact.
//
// Composition only: this package holds no business rules of its own. Each stage
// is a pure function of its input plus the immutable Project and index, which is
// what makes output byte-identical across runs (FR-026).
//
// Layer: Orchestration layer.
package analyze
