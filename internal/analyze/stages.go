package analyze

import (
	"github.com/mohamedelfeky22/Backstory/internal/index"
	"github.com/mohamedelfeky22/Backstory/internal/model"
	"github.com/mohamedelfeky22/Backstory/internal/parse/dotnet"
	"github.com/mohamedelfeky22/Backstory/internal/parse/generic"
	"github.com/mohamedelfeky22/Backstory/internal/redact"
	"github.com/mohamedelfeky22/Backstory/internal/resolve"
	"github.com/mohamedelfeky22/Backstory/internal/source"
)

// parsed is what a parser produced, independent of which one ran.
type parsed struct {
	err       *model.Error
	frames    []model.Frame
	truncated bool
}

// parseCaptured dispatches to a parser based on what the output looks like.
//
// A plain switch calling a concrete function. There is deliberately no Parser
// interface, no registry and no plugin table: FR-018 and Principle IX forbid
// designing that abstraction before a second reference language exists to
// shape it. When one is added, that is when the contract gets designed.
func parseCaptured(c model.CapturedOutput) parsed {
	switch c.Kind {
	case model.KindException:
		r := dotnet.Parse(c.Cleaned)
		return parsed{err: r.Err, frames: r.Frames, truncated: r.Truncated}

	default:
		// Build output, test output and anything unrecognised go through the
		// path:line fallback, which handles a surprising share of them.
		return parsed{frames: generic.Extract(c.Cleaned)}
	}
}

// resolveFrames maps frames onto real files.
func resolveFrames(ix *index.Index, frames []model.Frame) []model.Frame {
	return resolve.Frames(ix, frames)
}

// readWindows reads source around each resolved user-code frame.
//
// Windows are read only for user code: framework frames are code the developer
// did not write and cannot change, so showing their source would be noise.
// This is also why the window cap is applied to user frames rather than all
// frames -- the cap should bound work that matters, not work already skipped.
//
// A frame whose file cannot be read is demoted back to unresolved with
// file_unreadable rather than left claiming a path that produced nothing. That
// keeps the frame invariant true and keeps the accounting honest.
func readWindows(r *redact.Redactor, frames []model.Frame, context int) []model.CodeWindow {
	windows := make([]model.CodeWindow, 0, model.LimitWindowCount)

	for i := range frames {
		f := &frames[i]
		if !f.Resolved() || f.Line == nil {
			continue
		}
		if len(windows) >= model.LimitWindowCount {
			break
		}

		window, err := source.Read(*f.ResolvedPath, *f.Line, context)
		if err != nil {
			resolve.MarkUnresolved(f, model.ReasonFileUnreadable)
			continue
		}

		window.FrameOrdinal = f.Ordinal
		window.Lines = r.Lines(window.Lines)
		windows = append(windows, window)
	}

	return windows
}

// windowNotice reports the window cap when it fires.
func windowNotice(frames []model.Frame, windows []model.CodeWindow) (model.CapNotice, bool) {
	eligible := 0
	for i := range frames {
		if frames[i].Resolved() && frames[i].Line != nil {
			eligible++
		}
	}
	if eligible <= len(windows) {
		return model.CapNotice{}, false
	}

	return model.CapNotice{
		Cap:    model.CapWindowCount,
		Limit:  model.LimitWindowCount,
		Detail: "source shown for the first " + itoa(len(windows)) + " of " + itoa(eligible) + " resolved frames",
	}, true
}

func itoa(n int) string {
	if n == 0 {
		return "0"
	}
	var buf [20]byte
	i := len(buf)
	for n > 0 {
		i--
		buf[i] = byte('0' + n%10)
		n /= 10
	}
	return string(buf[i:])
}
