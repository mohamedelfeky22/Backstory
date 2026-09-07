// Package render turns an AnalysisResult into output.
//
// Two renderers: human-readable text for a terminal, and JSON conforming to
// contracts/analysis-output.schema.json for the corpus runner. Wire field names
// and enum values are snake_case and are contract, not style.
//
// Layer: Delivery layer.
package render
