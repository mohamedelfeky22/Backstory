package source

import (
	"errors"
	"fmt"
	"os"
	"strings"
	"unicode/utf8"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// ErrFileTooLarge means the file exceeded the size cap and was not read.
var ErrFileTooLarge = errors.New("source file exceeds size cap")

// DefaultContext is how many lines are shown either side of the failing line.
const DefaultContext = 10

// Read returns a window of source around focusLine.
//
// The file is only ever read. Principle VI forbids writing to a developer's
// source, and SC-006 verifies by checksum that nothing changed.
//
// Reading is deliberately forgiving. A file with an unexpected encoding, or a
// line number past the end because the file was edited after the crash, still
// produces a usable window -- the developer needs to see their code at the
// moment they most need to see it, and an error message instead of source is
// the least useful thing this could do.
func Read(path string, focusLine, context int) (model.CodeWindow, error) {
	if context <= 0 {
		context = DefaultContext
	}

	info, err := os.Stat(path)
	if err != nil {
		return model.CodeWindow{}, fmt.Errorf("stat source %s: %w", path, err)
	}
	if info.Size() > model.LimitFileSizeBytes {
		return model.CodeWindow{}, fmt.Errorf("%s (%d bytes): %w", path, info.Size(), ErrFileTooLarge)
	}

	raw, err := os.ReadFile(path)
	if err != nil {
		return model.CodeWindow{}, fmt.Errorf("read source %s: %w", path, err)
	}

	text, encoding := decode(raw)
	lines := strings.Split(text, "\n")

	// A trailing newline produces a final empty element that is not a real line.
	if n := len(lines); n > 0 && lines[n-1] == "" {
		lines = lines[:n-1]
	}

	return buildWindow(path, lines, focusLine, context, encoding), nil
}

// buildWindow clamps the requested range to the file and marks the focus line.
func buildWindow(path string, lines []string, focusLine, context int, encoding model.Encoding) model.CodeWindow {
	total := len(lines)

	beyondEOF := focusLine > total || focusLine < 1
	anchor := focusLine
	if beyondEOF {
		// Show the tail rather than nothing. The developer can still see the
		// shape of the file and work out that it moved on since the crash.
		anchor = total
	}

	start := max(1, anchor-context)
	end := min(total, anchor+context)

	window := model.CodeWindow{
		FrameOrdinal: -1, // assigned by the caller that owns the frame
		Path:         path,
		StartLine:    start,
		EndLine:      end,
		FocusLine:    focusLine,
		BeyondEOF:    beyondEOF,
		Encoding:     encoding,
		Lines:        make([]model.SourceLine, 0, end-start+1),
	}

	for n := start; n <= end; n++ {
		window.Lines = append(window.Lines, model.SourceLine{
			Number: n,
			Text:   strings.TrimRight(lines[n-1], "\r"),
		})
	}

	return window
}

// decode turns file bytes into text, reporting which encoding was used.
//
// Byte-order marks are honoured, valid UTF-8 is used as-is, and anything else
// falls back to a byte-to-rune mapping. The fallback is lossy for non-Latin
// text but never fails, which is the right trade for a viewer.
func decode(raw []byte) (string, model.Encoding) {
	switch {
	case len(raw) >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF:
		return string(raw[3:]), model.EncodingUTF8BOM

	case len(raw) >= 2 && raw[0] == 0xFF && raw[1] == 0xFE:
		return decodeUTF16(raw[2:], false), model.EncodingUTF16LE

	case len(raw) >= 2 && raw[0] == 0xFE && raw[1] == 0xFF:
		return decodeUTF16(raw[2:], true), model.EncodingUTF16BE

	case utf8.Valid(raw):
		return string(raw), model.EncodingUTF8

	default:
		runes := make([]rune, len(raw))
		for i, b := range raw {
			runes[i] = rune(b)
		}
		return string(runes), model.EncodingFallback
	}
}

// decodeUTF16 converts UTF-16 code units to a string, handling surrogate pairs.
func decodeUTF16(raw []byte, bigEndian bool) string {
	units := make([]uint16, 0, len(raw)/2)
	for i := 0; i+1 < len(raw); i += 2 {
		if bigEndian {
			units = append(units, uint16(raw[i])<<8|uint16(raw[i+1]))
			continue
		}
		units = append(units, uint16(raw[i+1])<<8|uint16(raw[i]))
	}

	var b strings.Builder
	b.Grow(len(units))
	for i := 0; i < len(units); i++ {
		u := units[i]
		if u >= 0xD800 && u <= 0xDBFF && i+1 < len(units) {
			low := units[i+1]
			if low >= 0xDC00 && low <= 0xDFFF {
				b.WriteRune(rune(u-0xD800)<<10 | rune(low-0xDC00) + 0x10000)
				i++
				continue
			}
		}
		b.WriteRune(rune(u))
	}
	return b.String()
}
