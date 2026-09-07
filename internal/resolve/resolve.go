package resolve

import (
	"path/filepath"

	"github.com/mohamedelfeky22/Backstory/internal/index"
	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// Frames maps every frame onto a real file, or records why it could not be
// (FR-010, FR-011, FR-012, FR-013).
//
// Every frame leaves this function with exactly one of ResolvedPath and
// UnresolvedReason set. Nothing is dropped, and nothing is resolved without an
// account of how.
func Frames(ix *index.Index, frames []model.Frame) []model.Frame {
	for i := range frames {
		resolveOne(ix, &frames[i])
	}
	return frames
}

// resolveOne resolves a single frame in place.
func resolveOne(ix *index.Index, f *model.Frame) {
	if f.FileRef == nil {
		// No path in the trace at all -- typically a release build with no
		// debug symbols. The frame still exists and is still reported.
		MarkUnresolved(f, model.ReasonNoFileInfo)
		return
	}

	rel, outcome := ix.Lookup(*f.FileRef)
	switch outcome {
	case index.Found:
		MarkResolved(f, filepath.Join(ix.Root(), filepath.FromSlash(rel)))

	case index.Ambiguous:
		// Several project files matched equally well. Refusing to choose is
		// the point: a plausible wrong file would send the developer, and
		// later the agent, to source that never ran.
		MarkUnresolved(f, model.ReasonAmbiguous)

	default:
		MarkUnresolved(f, model.ReasonNotInProject)
	}
}

// MarkResolved records that a frame maps to path.
//
// IsUserCode is derived here and nowhere else: a frame is the developer's code
// precisely when it resolved to a file inside their project. That is the
// definition Build Spec 5.1 uses for the ranking signal, so making resolution
// the classifier keeps one source of truth.
func MarkResolved(f *model.Frame, path string) {
	f.ResolvedPath = &path
	f.UnresolvedReason = nil
	f.IsUserCode = true
}

// MarkUnresolved records why a frame could not be mapped.
//
// Paired with MarkResolved so the frame invariant cannot be broken by
// forgetting to clear the other field. Callers never assign these directly.
func MarkUnresolved(f *model.Frame, reason model.UnresolvedReason) {
	f.ResolvedPath = nil
	f.UnresolvedReason = &reason
	f.IsUserCode = false
}
