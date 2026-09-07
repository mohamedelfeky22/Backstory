package index

import (
	"bufio"
	"path/filepath"
	"strings"
)

// NewFromManifest builds an index from a list of project-relative paths
// instead of by walking a filesystem.
//
// This is the test seam SC-003 depends on. A corpus sample ships a few
// kilobytes of path manifest rather than a vendored repository, and the
// resulting index answers lookups through the exact code path New produces --
// same struct, same Lookup, same tie-breaking refusal.
//
// Deliberately a second constructor rather than an interface. The plan
// sanctioned one interface here; a constructor turned out to give the same
// substitutability with none, which leaves the codebase with zero interfaces
// and satisfies Principle IX more strictly than the plan required. Go
// interfaces are declared by consumers at the point of need, and no consumer
// needs one: everything takes a *Index.
func NewFromManifest(root string, relPaths []string) *Index {
	ix := &Index{
		root:       root,
		byFilename: make(map[string][]string, len(relPaths)),
	}

	for _, p := range relPaths {
		clean := strings.TrimSpace(p)
		if clean == "" || strings.HasPrefix(clean, "#") {
			continue
		}
		ix.add(filepath.ToSlash(clean))
	}

	ix.sortCandidates()
	return ix
}

// ParseManifest reads a newline-separated path manifest.
//
// Blank lines and lines beginning with # are ignored, so a corpus sample can
// annotate why a particular decoy path is present.
func ParseManifest(contents string) []string {
	var paths []string

	scanner := bufio.NewScanner(strings.NewReader(contents))
	scanner.Buffer(make([]byte, 0, 64*1024), 1<<20)

	for scanner.Scan() {
		line := strings.TrimSpace(scanner.Text())
		if line == "" || strings.HasPrefix(line, "#") {
			continue
		}
		paths = append(paths, line)
	}

	return paths
}
