package main

import (
	"errors"
	"fmt"
	"io"
	"os"
)

// errNoInput means neither stdin nor --input supplied anything.
var errNoInput = errors.New("no captured output supplied")

// readInput reads the captured output from a file or from stdin.
//
// This is the only place in the program that reads captured input. The caps
// that bound it live in internal/capture rather than here, so every future
// entrypoint -- the desktop app included -- inherits them instead of having to
// remember to reapply them.
func readInput(path string, stdin io.Reader, stdinIsTerminal bool) (string, error) {
	if path != "" {
		data, err := os.ReadFile(path)
		if err != nil {
			return "", fmt.Errorf("read input file %s: %w", path, err)
		}
		return string(data), nil
	}

	if stdinIsTerminal {
		// Nothing is piped in and no file was named. Blocking on an
		// interactive terminal would look like a hang.
		return "", errNoInput
	}

	data, err := io.ReadAll(stdin)
	if err != nil {
		return "", fmt.Errorf("read standard input: %w", err)
	}
	if len(data) == 0 {
		return "", errNoInput
	}
	return string(data), nil
}

// isTerminal reports whether f is attached to a character device.
//
// Used only to tell "nothing was piped in" from "an empty pipe", so a bare
// invocation prints usage instead of appearing to hang.
func isTerminal(f *os.File) bool {
	info, err := f.Stat()
	if err != nil {
		return false
	}
	return info.Mode()&os.ModeCharDevice != 0
}
