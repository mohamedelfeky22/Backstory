package project

import (
	"errors"
	"fmt"
	"os"
	"path/filepath"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// Sentinel errors for the ways a project root can be unusable. cmd/ maps any
// of these to exit code 2; nothing here decides that itself.
var (
	// ErrRootNotFound means the path does not exist.
	ErrRootNotFound = errors.New("project root does not exist")

	// ErrRootNotDirectory means the path exists but is a file.
	ErrRootNotDirectory = errors.New("project root is not a directory")

	// ErrRootUnreadable means the directory exists but cannot be listed.
	ErrRootUnreadable = errors.New("project root is not readable")
)

// Detect validates a project root and reports what was found there (FR-001,
// FR-002, FR-003).
//
// Validation failure is fatal and returns an error. Detection failure is not:
// a project whose language cannot be identified still analyses fine through
// the generic parser, so DetectedLanguage simply stays nil.
func Detect(root string) (model.Project, error) {
	abs, err := filepath.Abs(root)
	if err != nil {
		return model.Project{}, fmt.Errorf("resolve project root %q: %w", root, err)
	}

	info, err := os.Stat(abs)
	switch {
	case errors.Is(err, os.ErrNotExist):
		return model.Project{}, fmt.Errorf("%s: %w", abs, ErrRootNotFound)
	case err != nil:
		return model.Project{}, fmt.Errorf("stat project root %s: %w", abs, err)
	case !info.IsDir():
		return model.Project{}, fmt.Errorf("%s: %w", abs, ErrRootNotDirectory)
	}

	// Listing the directory is both the readability check and the input to
	// detection, so it costs nothing extra.
	entries, err := os.ReadDir(abs)
	if err != nil {
		return model.Project{}, fmt.Errorf("%s: %w", abs, ErrRootUnreadable)
	}

	names := make([]string, 0, len(entries))
	for _, e := range entries {
		names = append(names, e.Name())
	}

	language, buildSystem := detectStack(names)

	return model.Project{
		Root:             abs,
		IsGitWorkingTree: isGitWorkingTree(abs),
		DetectedLanguage: language,
		BuildSystem:      buildSystem,
	}, nil
}

// isGitWorkingTree reports whether root looks like a git working tree.
//
// It looks for .git on disk and never executes git. Principle VI forbids
// running project commands, and a directory listing answers the question just
// as well. A .git file rather than a directory is a worktree or submodule,
// which still counts.
func isGitWorkingTree(root string) bool {
	_, err := os.Stat(filepath.Join(root, ".git"))
	return err == nil
}
