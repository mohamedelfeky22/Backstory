package analyze

import (
	"fmt"

	"github.com/mohamedelfeky22/Backstory/internal/capture"
	"github.com/mohamedelfeky22/Backstory/internal/index"
	"github.com/mohamedelfeky22/Backstory/internal/model"
	"github.com/mohamedelfeky22/Backstory/internal/project"
	"github.com/mohamedelfeky22/Backstory/internal/redact"
)

// Options configures one analysis.
//
// Every field is data. Nothing here knows about flags, terminals, or exit
// codes -- cmd/ translates those into this struct and translates the result
// back out.
type Options struct {
	// ProjectRoot is the directory frames are resolved against.
	ProjectRoot string

	// Input is the captured output, already read into memory by cmd/.
	Input string

	// Context is how many source lines to show either side of a failing line.
	Context int
}

// Run executes the analysis pipeline:
//
//	detect -> capture -> classify -> parse -> resolve -> read -> redact
//
// Composition only. Every stage is a pure function of its input plus the
// immutable Project and index, which is what makes output byte-identical
// across runs (FR-026).
func Run(opts Options) (*model.AnalysisResult, error) {
	proj, err := project.Detect(opts.ProjectRoot)
	if err != nil {
		return nil, fmt.Errorf("detect project: %w", err)
	}

	ix, err := index.New(proj.Root)
	if err != nil {
		return nil, fmt.Errorf("index project: %w", err)
	}
	proj.IndexedFileCount = ix.Count()

	captured := capture.Capture(opts.Input)
	redactor := redact.New()

	result := &model.AnalysisResult{
		SchemaVersion: model.SchemaVersion,
		Project:       proj,
		Kind:          captured.Kind,
		Frames:        []model.Frame{},
		Windows:       []model.CodeWindow{},
		Notices:       captured.CapsApplied,
	}
	if result.Notices == nil {
		result.Notices = []model.CapNotice{}
	}

	parsed := parseCaptured(captured)
	result.Error = redactError(redactor, parsed.err)

	result.Frames = resolveFrames(ix, parsed.frames)

	// Frame.Raw is verbatim captured text and is echoed in the JSON document,
	// so it is a display path like any other and must be masked (FR-022).
	for i := range result.Frames {
		result.Frames[i].Raw = redactor.Text(result.Frames[i].Raw)
	}

	result.Windows = readWindows(redactor, result.Frames, opts.Context)

	// readWindows can demote a frame to file_unreadable, so the count is
	// taken after it rather than before.
	result.ResolvedCount = countResolved(result.Frames)

	if notice, fired := windowNotice(result.Frames, result.Windows); fired {
		result.Notices = append(result.Notices, notice)
	}
	if parsed.truncated {
		result.Notices = append(result.Notices, model.CapNotice{
			Cap:    model.CapFrameCount,
			Limit:  model.LimitFrameCount,
			Detail: "only the first " + itoa(model.LimitFrameCount) + " frames were parsed",
		})
	}

	result.Redaction = redactor.Report()
	return result, nil
}

// countResolved counts frames that mapped to a real file.
func countResolved(frames []model.Frame) int {
	n := 0
	for i := range frames {
		if frames[i].Resolved() {
			n++
		}
	}
	return n
}

// redactError masks an error chain in place, respecting the depth cap.
func redactError(r *redact.Redactor, e *model.Error) *model.Error {
	for cur, depth := e, 0; cur != nil && depth < model.MaxErrorChainDepth; cur, depth = cur.Inner, depth+1 {
		cur.Message = r.Text(cur.Message)
	}
	return e
}
