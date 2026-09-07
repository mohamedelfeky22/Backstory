package generic

import (
	"regexp"
	"strconv"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// rePathLine finds "path:line" and "path(line" references in arbitrary text.
//
// This one pattern covers a surprising share of build errors, linter output
// and test failures across ecosystems, which is exactly why the fallback earns
// its place for so little code:
//
//	src/app.js:42:8         eslint, tsc, most POSIX tooling
//	src/App.vue(17,3)       MSBuild-style diagnostics
//	/home/u/main.py:88      python, gcc, clang
//
// An optional drive prefix is allowed so Windows absolute paths survive; the
// colon inside "C:\" would otherwise terminate the path.
var rePathLine = regexp.MustCompile(`((?:[A-Za-z]:[\\/])?[^\s:*?"<>|,;]+\.[A-Za-z][A-Za-z0-9]{0,4})[:(]\s*(\d+)`)

// Extract pulls file references out of output that has no dedicated parser
// (FR-017).
//
// Deliberately shares no type or interface with the .NET parser. Dispatch is a
// plain switch in analyze; there is no registry and no plugin table, because
// FR-018 and Principle IX forbid designing the abstraction before a second
// reference language exists to test it against.
//
// Duplicate references are collapsed: build output repeats the same location
// on many lines, and twenty identical frames would bury the answer rather than
// reveal it.
func Extract(cleaned string) []model.Frame {
	var (
		frames  []model.Frame
		seen    = make(map[string]bool)
		ordinal int
	)

	for _, line := range strings.Split(cleaned, "\n") {
		for _, m := range rePathLine.FindAllStringSubmatch(line, -1) {
			if len(frames) >= model.LimitFrameCount {
				return frames
			}

			path := m[1]
			lineNo, err := strconv.Atoi(m[2])
			if err != nil {
				continue
			}

			key := path + ":" + m[2]
			if seen[key] {
				continue
			}
			seen[key] = true

			file, n := path, lineNo
			frames = append(frames, model.Frame{
				Ordinal:   ordinal,
				Raw:       strings.TrimSpace(line),
				Symbol:    pathBase(path),
				RawSymbol: pathBase(path),
				FileRef:   &file,
				Line:      &n,
			})
			ordinal++
		}
	}

	return frames
}

// pathBase returns the filename, used as a stand-in symbol since generic
// output carries no function name.
func pathBase(p string) string {
	if i := strings.LastIndexAny(p, `/\`); i >= 0 {
		return p[i+1:]
	}
	return p
}
