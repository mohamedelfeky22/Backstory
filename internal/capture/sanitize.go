package capture

import (
	"strings"
	"unicode"
	"unicode/utf8"
)

// sanitize strips ANSI escape sequences and control characters (FR-009).
//
// Two reasons this matters. Practically, terminal output pasted from a
// container or a CI log is full of colour codes that would defeat frame
// parsing. Constitutionally, Principle VIII requires control noise to be
// stripped before captured text is serialised, because escape sequences are a
// way to make text render as something other than what it is.
//
// Tabs and newlines survive; everything else in the control range does not.
// Invalid UTF-8 bytes are replaced rather than dropped, so byte offsets stay
// meaningful and a mangled file does not silently lose content.
func sanitize(s string) string {
	if !needsSanitizing(s) {
		return s
	}

	var b strings.Builder
	b.Grow(len(s))

	for i := 0; i < len(s); {
		if n := ansiSequenceLength(s[i:]); n > 0 {
			i += n
			continue
		}

		r, size := utf8.DecodeRuneInString(s[i:])
		switch {
		case r == utf8.RuneError && size == 1:
			b.WriteRune(unicode.ReplacementChar)
		case r == '\n' || r == '\t':
			b.WriteRune(r)
		case r == '\r':
			// Normalise CRLF to LF so line handling is uniform across the
			// Windows and POSIX traces this tool has to accept side by side.
			if i+1 < len(s) && s[i+1] == '\n' {
				i++
				continue
			}
			b.WriteRune('\n')
		case unicode.IsControl(r):
			// Dropped: bells, backspaces, and the rest carry no information
			// and can misrepresent what the text says.
		default:
			b.WriteRune(r)
		}
		i += size
	}

	return b.String()
}

// needsSanitizing avoids rebuilding the string when there is nothing to strip,
// which is the common case for a clean paste.
func needsSanitizing(s string) bool {
	for i := 0; i < len(s); i++ {
		c := s[i]
		if c == '\n' || c == '\t' {
			continue
		}
		if c < 0x20 || c == 0x7f {
			return true
		}
	}
	return !utf8.ValidString(s)
}

// ansiSequenceLength returns the byte length of an ANSI escape sequence at the
// start of s, or 0 if there is not one.
//
// Handles CSI (ESC [ … final) and OSC (ESC ] … BEL or ST), which together
// cover the colouring and title-setting that real terminal output contains.
func ansiSequenceLength(s string) int {
	if len(s) < 2 || s[0] != 0x1b {
		return 0
	}

	switch s[1] {
	case '[':
		for i := 2; i < len(s); i++ {
			if s[i] >= 0x40 && s[i] <= 0x7e {
				return i + 1
			}
		}
		return len(s)

	case ']':
		for i := 2; i < len(s); i++ {
			if s[i] == 0x07 {
				return i + 1
			}
			if s[i] == 0x1b && i+1 < len(s) && s[i+1] == '\\' {
				return i + 2
			}
		}
		return len(s)

	default:
		// A two-byte escape such as ESC c.
		return 2
	}
}
