package render

import (
	"fmt"
	"io"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// Text writes the human-readable analysis.
//
// The shape is fixed by contracts/cli.md, but unlike the JSON document this is
// not a parsing target and may change between builds.
//
// The one rule that is not cosmetic: every frame is accounted for. Resolved
// frames plus the per-reason unresolved counts equal the total, so a frame can
// never quietly disappear from the output (Principle VII).
func Text(w io.Writer, r *model.AnalysisResult) error {
	var b strings.Builder

	writeError(&b, r.Error)
	writeSuspects(&b, r)
	writeUnresolved(&b, r)
	writeNotices(&b, r)
	writeRedaction(&b, r.Redaction)

	if _, err := io.WriteString(w, b.String()); err != nil {
		return fmt.Errorf("write analysis: %w", err)
	}
	return nil
}

// writeError prints the exception type, message and inner chain.
func writeError(b *strings.Builder, e *model.Error) {
	if e == nil {
		return
	}

	fmt.Fprintf(b, "%s\n", e.Type)
	if e.Message != "" {
		fmt.Fprintf(b, "  %s\n", e.Message)
	}

	for inner, depth := e.Inner, 0; inner != nil && depth < model.MaxErrorChainDepth; inner, depth = inner.Inner, depth+1 {
		fmt.Fprintf(b, "  caused by %s: %s\n", inner.Type, inner.Message)
	}
	b.WriteString("\n")
}

// writeSuspects prints resolved frames with their source windows.
func writeSuspects(b *strings.Builder, r *model.AnalysisResult) {
	fmt.Fprintf(b, "SUSPECTS  %d of %d frames resolved into this project\n\n",
		r.ResolvedCount, len(r.Frames))

	if r.ResolvedCount == 0 {
		b.WriteString("  Nothing in this trace resolved to a file inside the project.\n")
		if r.Project.IndexedFileCount == 0 {
			b.WriteString("  The project index is empty -- check the --project path.\n")
		}
		b.WriteString("\n")
		return
	}

	windows := make(map[int]*model.CodeWindow, len(r.Windows))
	for i := range r.Windows {
		windows[r.Windows[i].FrameOrdinal] = &r.Windows[i]
	}

	for i := range r.Frames {
		f := &r.Frames[i]
		if !f.Resolved() {
			continue
		}

		line := 0
		if f.Line != nil {
			line = *f.Line
		}
		fmt.Fprintf(b, "> %s\n  %s:%d\n", f.Symbol, *f.ResolvedPath, line)

		if window := windows[f.Ordinal]; window != nil {
			writeWindow(b, window)
		}
		b.WriteString("\n")
	}
}

// writeWindow prints a source window with the failing line marked.
func writeWindow(b *strings.Builder, w *model.CodeWindow) {
	if w.BeyondEOF {
		fmt.Fprintf(b, "  (line %d is past the end of the file -- it has %d lines; showing the tail)\n",
			w.FocusLine, w.EndLine)
	}

	for _, line := range w.Lines {
		marker := "   "
		if line.Number == w.FocusLine {
			marker = ">> "
		}
		fmt.Fprintf(b, "  %s%5d | %s\n", marker, line.Number, line.Text)
	}
}

// writeUnresolved prints the accounting for frames that did not resolve.
func writeUnresolved(b *strings.Builder, r *model.AnalysisResult) {
	groups, total := groupUnresolved(r.Frames)
	if total == 0 {
		return
	}

	fmt.Fprintf(b, "UNRESOLVED  %d frames\n", total)
	for _, g := range groups {
		fmt.Fprintf(b, "  %4d  %-16s %s\n", g.Count, reasonLabel(g.Reason), g.Example)
	}

	// The accounting guarantee, stated in the output so it can be checked by
	// eye as well as by test.
	if total+r.ResolvedCount != len(r.Frames) {
		fmt.Fprintf(b, "  WARNING: %d frames unaccounted for\n",
			len(r.Frames)-total-r.ResolvedCount)
	}
	b.WriteString("\n")
}

// writeNotices prints every cap that fired. Caps are never silent.
func writeNotices(b *strings.Builder, r *model.AnalysisResult) {
	if len(r.Notices) == 0 {
		return
	}

	b.WriteString("LIMITS APPLIED\n")
	for _, n := range r.Notices {
		fmt.Fprintf(b, "  %s\n", n.Detail)
	}
	b.WriteString("\n")
}

// writeRedaction reports what was withheld.
//
// Printed even when nothing was masked, so "nothing was withheld" is something
// the developer is told rather than something they have to assume.
func writeRedaction(b *strings.Builder, report model.RedactionReport) {
	if report.Count == 0 {
		b.WriteString("REDACTED  nothing\n")
		return
	}

	kinds := make([]string, 0, len(report.ByKind))
	for kind, n := range report.ByKind {
		kinds = append(kinds, fmt.Sprintf("%s x%d", kind, n))
	}
	sortStrings(kinds)

	fmt.Fprintf(b, "REDACTED  %d value(s)  (%s)\n", report.Count, strings.Join(kinds, ", "))
}

// sortStrings keeps output deterministic without importing sort twice.
func sortStrings(s []string) {
	for i := 1; i < len(s); i++ {
		for j := i; j > 0 && s[j] < s[j-1]; j-- {
			s[j], s[j-1] = s[j-1], s[j]
		}
	}
}
