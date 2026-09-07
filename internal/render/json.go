package render

import (
	"encoding/json"
	"fmt"
	"io"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// JSON writes the machine-readable analysis document.
//
// This is the stable contract the corpus runner consumes; see
// contracts/analysis-output.schema.json. Field names and enum values are
// snake_case wire data, fixed by that schema rather than by Go convention.
//
// Output is deterministic: encoding/json sorts map keys, and every slice was
// ordered upstream. FR-026 requires byte-identical output for identical input,
// and SC-007 tests it.
func JSON(w io.Writer, result *model.AnalysisResult) error {
	if err := result.Validate(); err != nil {
		// Emitting a document that violates its own schema would be worse
		// than emitting nothing: the corpus runner would consume it happily.
		return fmt.Errorf("refusing to emit an invalid analysis: %w", err)
	}

	enc := json.NewEncoder(w)
	enc.SetIndent("", "  ")
	enc.SetEscapeHTML(false)

	if err := enc.Encode(normalise(*result)); err != nil {
		return fmt.Errorf("encode analysis: %w", err)
	}
	return nil
}

// normalise replaces nil slices and maps with empty ones.
//
// The schema requires arrays and objects, and a nil slice in Go encodes as
// null. Working on a copy keeps this from mutating the caller's result.
func normalise(r model.AnalysisResult) model.AnalysisResult {
	if r.Frames == nil {
		r.Frames = []model.Frame{}
	}
	if r.Windows == nil {
		r.Windows = []model.CodeWindow{}
	}
	if r.Notices == nil {
		r.Notices = []model.CapNotice{}
	}
	if r.Redaction.ByKind == nil {
		r.Redaction.ByKind = map[model.RedactionKind]int{}
	}
	return r
}
