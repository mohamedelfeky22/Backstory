package dotnet

import (
	"regexp"
	"strconv"
	"strings"
)

// reLocation extracts the file and line from the tail of a frame line.
//
// The shape is:
//
//	...Process(Order order) in C:\build\src\OrderService.cs:line 18
//	                       ^^^ ^^ ^^^^^^^^^^^^^^^^^^^^^^^^ ^^^^ ^^
//	                        |   |            |               |   line
//	                        |   |            path            keyword
//	                        |   separator word
//	                        end of the parameter list
//
// The separator word and the "line" keyword come from framework resource
// strings and are translated on a localised runtime, so neither is matched
// literally. What anchors the match is structural: a closing parenthesis, then
// a path, then a colon, then digits at end of line. `\D{0,24}` spans whatever
// the runtime calls "line" without caring what language it is in.
var reLocation = regexp.MustCompile(`\)\s+\S+\s+(.+?):\s*\D{0,24}(\d+)\s*$`)

// parsedFrame is the raw text of one frame line, before demangling.
type parsedFrame struct {
	symbol  string
	file    string
	line    int
	hasFile bool
}

// parseFrameLine reads one line as a stack frame, reporting whether it is one.
//
// A frame line is indented, has a leading marker word ("at", or its
// translation), and carries a dotted symbol followed by a parameter list. The
// location tail is optional: a release build without debug symbols produces
// frames with a symbol and nothing else, and those still matter -- they become
// no_file_info rather than disappearing.
func parseFrameLine(line string) (parsedFrame, bool) {
	body := strings.TrimLeft(line, " \t")
	if body == line || body == "" {
		// Frame lines are always indented. The exception header is not.
		return parsedFrame{}, false
	}

	// Drop the marker word ("at"). Its spelling is not load-bearing.
	space := strings.IndexAny(body, " \t")
	if space < 0 {
		return parsedFrame{}, false
	}
	rest := strings.TrimLeft(body[space:], " \t")

	open := strings.IndexByte(rest, '(')
	if open <= 0 {
		return parsedFrame{}, false
	}

	symbol := rest[:open]
	if !strings.Contains(symbol, ".") {
		// A dotted symbol is what separates a frame from prose that happens
		// to contain a bracket.
		return parsedFrame{}, false
	}

	frame := parsedFrame{symbol: symbol}

	if m := reLocation.FindStringSubmatch(rest); m != nil {
		n, err := strconv.Atoi(m[2])
		if err == nil {
			frame.file = strings.TrimSpace(m[1])
			frame.line = n
			frame.hasFile = true
		}
	}

	return frame, true
}
