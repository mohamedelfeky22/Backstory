package index

import "strings"

// Outcome is the result of looking a file reference up in the index.
type Outcome int

const (
	// Found means exactly one project file matched best.
	Found Outcome = iota

	// NotFound means no project file bears that filename -- framework or
	// third-party code.
	NotFound

	// Ambiguous means two or more project files matched equally well.
	// Backstory refuses to choose between them.
	Ambiguous
)

// Lookup maps a file reference from a stack trace onto a project file.
//
// The reference is usually an absolute path recorded on whatever machine
// compiled the code, so its leading segments say nothing about this checkout.
// Only the trailing segments are stable, so matching uses the longest common
// trailing run:
//
//	frame:  C:/build/agent/_work/src/Services/OrderService.cs
//	local:                       src/Services/OrderService.cs   <- 3 segments
//
// Ties are never broken. If two files match equally well the answer is
// Ambiguous, because a plausible wrong file is far more damaging than an
// honest refusal -- it sends the developer, and later the agent, to source
// that never ran. This is Principle VII expressed as an algorithm, and it is
// why FR-013 forbids guessing.
func (ix *Index) Lookup(ref string) (string, Outcome) {
	segments := splitRef(ref)
	if len(segments) == 0 {
		return "", NotFound
	}

	candidates := ix.byFilename[segments[len(segments)-1]]
	if len(candidates) == 0 {
		return "", NotFound
	}

	bestPath := ""
	bestScore := 0
	tied := 0

	// candidates is sorted at build time, so this scan is deterministic.
	for _, candidate := range candidates {
		score := commonSuffixLen(splitRef(candidate), segments)
		switch {
		case score > bestScore:
			bestScore, bestPath, tied = score, candidate, 1
		case score == bestScore:
			tied++
		}
	}

	if tied > 1 {
		return "", Ambiguous
	}
	return bestPath, Found
}

// splitRef normalises a path reference into case-folded segments.
//
// Separators vary (a Windows trace analysed on Linux, or the reverse) and
// Windows paths are case-insensitive, so both are normalised away before
// comparison. Empty segments from doubled separators are dropped.
func splitRef(ref string) []string {
	normalised := strings.ToLower(strings.ReplaceAll(ref, "\\", "/"))

	parts := strings.Split(normalised, "/")
	segments := parts[:0]
	for _, p := range parts {
		if p != "" && p != "." {
			segments = append(segments, p)
		}
	}
	return segments
}

// commonSuffixLen counts how many trailing segments two paths share.
func commonSuffixLen(a, b []string) int {
	n := 0
	for n < len(a) && n < len(b) {
		if a[len(a)-1-n] != b[len(b)-1-n] {
			break
		}
		n++
	}
	return n
}
