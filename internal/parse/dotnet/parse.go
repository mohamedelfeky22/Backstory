package dotnet

import (
	"regexp"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// reHeader matches an exception header: a dotted type, a colon, a message.
//
// The optional "--->" prefix introduces an inner exception. Frame lines cannot
// match this because their marker word is followed by a space rather than a
// dot, but frames are tested first regardless.
var reHeader = regexp.MustCompile(`^\s*(?:--->\s*)?((?:[A-Za-z_]\w*\.)+[A-Za-z_]\w*(?:\+\w+)?)\s*:\s*(.*)$`)

// Result is everything the parser extracted.
type Result struct {
	Err    *model.Error
	Frames []model.Frame

	// Truncated reports that the frame cap fired.
	Truncated bool
}

// Parse reads .NET exception output into an error chain and ordered frames
// (FR-005, FR-006, FR-007, FR-008).
//
// Pure: text in, domain out. It resolves nothing and opens nothing -- mapping
// a file reference onto a real path is the resolver's job, and keeping that
// separation is what lets this run against a corpus with no filesystem.
//
// Frames are returned in the order they appeared, including the inner
// exception's frames, because the deepest frame is the one that threw and it
// appears first.
func Parse(cleaned string) Result {
	var (
		result  Result
		chain   []*model.Error
		ordinal int
	)

	for _, line := range strings.Split(cleaned, "\n") {
		if isSeparator(line) {
			continue
		}

		if parsed, ok := parseFrameLine(line); ok {
			if len(result.Frames) >= model.LimitFrameCount {
				result.Truncated = true
				continue
			}
			result.Frames = append(result.Frames, buildFrame(ordinal, line, parsed))
			ordinal++
			continue
		}

		if m := reHeader.FindStringSubmatch(line); m != nil {
			chain = append(chain, &model.Error{
				Type:    m[1],
				Message: strings.TrimSpace(m[2]),
			})
		}
	}

	result.Err = linkChain(chain)
	return result
}

// buildFrame turns a parsed line into a domain frame.
//
// Every frame leaves here unresolved. Resolution is a separate stage with a
// separate input (the project index), and conflating them would make the
// parser untestable without a filesystem.
func buildFrame(ordinal int, raw string, parsed parsedFrame) model.Frame {
	symbol, note := demangle(parsed.symbol)
	if note != "" {
		symbol += " (" + note + ")"
	}

	frame := model.Frame{
		Ordinal:   ordinal,
		Raw:       strings.TrimRight(raw, " \t"),
		Symbol:    symbol,
		RawSymbol: parsed.symbol,
	}

	if parsed.hasFile {
		file, line := parsed.file, parsed.line
		frame.FileRef = &file
		frame.Line = &line
	}

	return frame
}

// linkChain wires headers into an inner-exception chain.
//
// .NET prints the outermost exception first and each inner one after a
// "--->", so the order encountered is outer to inner. Depth is capped for the
// same reason input is: nothing derived from captured text may be unbounded.
func linkChain(chain []*model.Error) *model.Error {
	if len(chain) == 0 {
		return nil
	}

	if len(chain) > model.MaxErrorChainDepth {
		chain = chain[:model.MaxErrorChainDepth]
	}

	for i := 0; i < len(chain)-1; i++ {
		chain[i].Inner = chain[i+1]
	}
	return chain[0]
}

// isSeparator reports whether a line is one of the runtime's segment markers.
//
// Matched structurally on the leading dashes rather than on the English text,
// which is localised.
func isSeparator(line string) bool {
	return strings.HasPrefix(strings.TrimSpace(line), "---") &&
		!strings.HasPrefix(strings.TrimSpace(line), "--->")
}
