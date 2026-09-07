// Command backstory resolves a captured error to the source that produced it.
//
// Layer: delivery. This is the only package that reads flags, touches stdio,
// or calls os.Exit. Everything inner returns values and errors and lets this
// layer decide what they mean to a user.
package main

import (
	"errors"
	"flag"
	"fmt"
	"os"

	"github.com/mohamedelfeky22/Backstory/internal/analyze"
	"github.com/mohamedelfeky22/Backstory/internal/model"
	"github.com/mohamedelfeky22/Backstory/internal/project"
	"github.com/mohamedelfeky22/Backstory/internal/render"
	"github.com/mohamedelfeky22/Backstory/internal/source"
)

// version is overridden at build time with -ldflags.
var version = "0.1.0-dev"

// Exit codes, fixed by contracts/cli.md.
//
// 1 and 2 are deliberately distinct: "ran fine, found nothing" and "could not
// run" are different answers, and the Week 4 CLI wrapper needs to tell them
// apart to decide whether to open a case.
const (
	exitResolved   = 0
	exitNoSuspects = 1
	exitUsage      = 2
)

func main() {
	os.Exit(run())
}

// run is main's body, returning an exit code instead of calling os.Exit so it
// stays testable.
func run() int {
	fs := flag.NewFlagSet("backstory", flag.ContinueOnError)
	fs.SetOutput(os.Stderr)

	var (
		projectRoot = fs.String("project", ".", "project root to resolve frames against")
		inputPath   = fs.String("input", "", "read captured output from this file instead of stdin")
		asJSON      = fs.Bool("json", false, "emit the machine-readable document")
		context     = fs.Int("context", source.DefaultContext, "source lines either side of the failing line")
		showVersion = fs.Bool("version", false, "print version and exit")
	)

	// Note the absence of a flag to disable redaction. Principle VIII admits
	// no exception, so no bypass is offered -- see contracts/cli.md.

	fs.Usage = func() {
		fmt.Fprintf(os.Stderr, "backstory - see the source behind an error\n\n")
		fmt.Fprintf(os.Stderr, "usage:\n  dotnet test 2>&1 | backstory --project .\n")
		fmt.Fprintf(os.Stderr, "  backstory --input crash.txt --project D:/Projects/App\n\n")
		fs.PrintDefaults()
	}

	if err := fs.Parse(os.Args[1:]); err != nil {
		return exitUsage
	}

	if *showVersion {
		fmt.Fprintf(os.Stdout, "backstory %s\n", version)
		return exitResolved
	}

	input, err := readInput(*inputPath, os.Stdin, isTerminal(os.Stdin))
	if err != nil {
		if errors.Is(err, errNoInput) {
			fmt.Fprintln(os.Stderr, "backstory: nothing to analyse. Pipe output in, or pass --input.")
			fs.Usage()
			return exitUsage
		}
		fmt.Fprintf(os.Stderr, "backstory: %v\n", err)
		return exitUsage
	}

	result, err := analyze.Run(analyze.Options{
		ProjectRoot: *projectRoot,
		Input:       input,
		Context:     *context,
	})
	if err != nil {
		fmt.Fprintf(os.Stderr, "backstory: %v\n", err)
		if isProjectError(err) {
			fmt.Fprintln(os.Stderr, "hint: --project must point at the root of the project the error came from.")
		}
		return exitUsage
	}

	if err := emit(*asJSON, result); err != nil {
		fmt.Fprintf(os.Stderr, "backstory: %v\n", err)
		return exitUsage
	}

	if result.ResolvedCount == 0 {
		return exitNoSuspects
	}
	return exitResolved
}

// emit writes the result in the requested form. stdout carries only the
// analysis, so the corpus runner can consume it directly.
func emit(asJSON bool, result *model.AnalysisResult) error {
	if asJSON {
		return render.JSON(os.Stdout, result)
	}
	return render.Text(os.Stdout, result)
}

// isProjectError reports whether the failure was the project root rather than
// the captured text, so the hint is only offered when it would help.
func isProjectError(err error) bool {
	return errors.Is(err, project.ErrRootNotFound) ||
		errors.Is(err, project.ErrRootNotDirectory) ||
		errors.Is(err, project.ErrRootUnreadable)
}
