package capture

import (
	"fmt"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// applyCaps bounds captured text by total size and per-line length (FR-027).
//
// These are a security control, not a performance tweak: Principle VIII
// requires that no single crafted line can dominate the output, because the
// text may have been written by someone other than the developer. They live
// here rather than at the entrypoint so every caller inherits them.
//
// Nothing is truncated silently. Each cap that fires produces a CapNotice that
// travels with the result all the way to the renderer.
func applyCaps(raw string) (string, []model.CapNotice) {
	var notices []model.CapNotice

	if len(raw) > model.LimitTotalInputBytes {
		raw = raw[:model.LimitTotalInputBytes]
		notices = append(notices, model.CapNotice{
			Cap:   model.CapTotalInput,
			Limit: model.LimitTotalInputBytes,
			Detail: fmt.Sprintf("input truncated to %d MB; the remainder was not analysed",
				model.LimitTotalInputBytes>>20),
		})
	}

	capped, truncatedLines := capLines(raw)
	if truncatedLines > 0 {
		notices = append(notices, model.CapNotice{
			Cap:   model.CapLineLength,
			Limit: model.LimitLineLengthBytes,
			Detail: fmt.Sprintf("%d line(s) longer than %d KB were truncated",
				truncatedLines, model.LimitLineLengthBytes>>10),
		})
	}

	return capped, notices
}

// capLines truncates over-long lines and reports how many it cut.
//
// A truncated line keeps a visible marker rather than ending abruptly, so a
// reader can tell the difference between a line that was cut and a line that
// genuinely ended there (Principle VII).
func capLines(s string) (string, int) {
	if !hasOverlongLine(s) {
		return s, 0
	}

	lines := strings.Split(s, "\n")
	truncated := 0
	for i, line := range lines {
		if len(line) <= model.LimitLineLengthBytes {
			continue
		}
		lines[i] = line[:model.LimitLineLengthBytes] + " …[line truncated]"
		truncated++
	}
	return strings.Join(lines, "\n"), truncated
}

// hasOverlongLine avoids the split and rejoin in the common case where no line
// is anywhere near the limit.
func hasOverlongLine(s string) bool {
	start := 0
	for i := 0; i < len(s); i++ {
		if s[i] != '\n' {
			continue
		}
		if i-start > model.LimitLineLengthBytes {
			return true
		}
		start = i + 1
	}
	return len(s)-start > model.LimitLineLengthBytes
}
