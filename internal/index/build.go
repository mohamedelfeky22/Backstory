package index

import (
	"fmt"
	"io/fs"
	"path/filepath"
	"sort"
	"strings"
)

// skipDirs are never indexed.
//
// This is a correctness rule, not an optimisation. bin and obj hold copies and
// generated variants of source files; indexing them manufactures ties in the
// longest-suffix match, which makes Lookup report "ambiguous" for frames that
// would otherwise resolve perfectly well.
var skipDirs = map[string]bool{
	".git":         true,
	"bin":          true,
	"obj":          true,
	"node_modules": true,
	"packages":     true,
	".vs":          true,
	".idea":        true,
	"dist":         true,
	".backstory":   true,
}

// Index maps filenames to the project files that bear them.
//
// One walk builds it; every frame lookup is then a hash hit plus a scan of a
// handful of candidates. That is what keeps a full analysis inside the
// two-second budget on a repository of any realistic size.
type Index struct {
	root string

	// byFilename is keyed on the case-folded filename. Values are
	// project-relative slash-separated paths in their original on-disk
	// casing, because that casing is what gets shown to the developer.
	byFilename map[string][]string

	fileCount int
}

// New walks a project root and indexes every file outside the skip list.
func New(root string) (*Index, error) {
	ix := &Index{
		root:       root,
		byFilename: make(map[string][]string),
	}

	walkErr := filepath.WalkDir(root, func(path string, d fs.DirEntry, err error) error {
		if err != nil {
			// An unreadable subtree is skipped rather than fatal. A project
			// with one permission-denied directory should still analyse.
			if d != nil && d.IsDir() {
				return fs.SkipDir
			}
			return nil
		}

		if d.IsDir() {
			if path != root && skipDirs[strings.ToLower(d.Name())] {
				return fs.SkipDir
			}
			return nil
		}

		rel, relErr := filepath.Rel(root, path)
		if relErr != nil {
			return nil
		}
		ix.add(filepath.ToSlash(rel))
		return nil
	})
	if walkErr != nil {
		return nil, fmt.Errorf("walk project %s: %w", root, walkErr)
	}

	ix.sortCandidates()
	return ix, nil
}

// add records one project-relative path.
func (ix *Index) add(rel string) {
	name := strings.ToLower(pathBase(rel))
	ix.byFilename[name] = append(ix.byFilename[name], rel)
	ix.fileCount++
}

// sortCandidates orders every candidate list.
//
// Determinism is a correctness property here, not tidiness: directory walk
// order varies between filesystems, and FR-026 requires byte-identical output
// for identical input. Sorting once at build time makes every later scan
// deterministic without sorting again.
func (ix *Index) sortCandidates() {
	for name := range ix.byFilename {
		sort.Strings(ix.byFilename[name])
	}
}

// Root returns the absolute project root the index was built from.
func (ix *Index) Root() string { return ix.root }

// Count returns how many files were indexed. Surfaced in output so a
// suspiciously small index is visible rather than silently producing
// "not in project" for everything.
func (ix *Index) Count() int { return ix.fileCount }

// pathBase returns the final segment of a slash-separated path.
func pathBase(p string) string {
	if i := strings.LastIndexByte(p, '/'); i >= 0 {
		return p[i+1:]
	}
	return p
}
