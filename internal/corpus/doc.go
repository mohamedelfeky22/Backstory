// Package corpus loads corpus samples and runs them through the real pipeline.
//
// Test support for SC-003: at least 30 real traces resolving their top user
// frame correctly at least 95% of the time. Samples supply a path manifest
// instead of a checkout, exercising the production lookup code without
// vendoring whole repositories.
//
// Layer: Test support.
package corpus
