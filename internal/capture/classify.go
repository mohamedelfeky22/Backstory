package capture

import (
	"regexp"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// Signals that identify what kind of output was captured (FR-004).
//
// Classification only decides which parser runs. Getting it wrong costs
// accuracy, never correctness: the generic fallback resolves whatever file
// references it finds regardless.
var (
	// A .NET frame line is the strongest available signal, and it is
	// structural rather than lexical -- see reFrameLine in parse/dotnet.
	reExceptionFrame = regexp.MustCompile(`(?m)^\s+\w+\s+\S+.*$`)

	// "Namespace.Type: message" at the start of a line.
	reExceptionHeader = regexp.MustCompile(`(?m)^\s*(?:[\w.]+\.)+\w*(?:Exception|Error)\b\s*:`)

	// MSBuild and Roslyn diagnostics: "File.cs(12,5): error CS1002: ...".
	reBuildDiagnostic = regexp.MustCompile(`(?m)^.*\(\d+,\d+\):\s*(?:error|warning)\s+\w+\d+\s*:`)
)

// Test-runner vocabulary. Matched case-insensitively against whole lines to
// avoid firing on the word "failed" appearing inside an exception message.
var testSignals = []string{
	"failed!", "passed!", "test run failed", "tests failed",
	"assert.", "xunit", "nunit", "mstest",
	"failures:", "expected:", "but was:",
}

// Build vocabulary that is not a structured diagnostic.
var buildSignals = []string{
	"build failed", "compilation failed", "msbuild",
	"error cs", "error msb",
}

// classify determines what sort of output this is.
//
// Order matters: an exception thrown during a test run is still an exception,
// and resolving its frames is more useful than knowing a test failed. So the
// exception check comes first and the vocabulary checks only run when no
// stack structure was found.
func classify(cleaned string) model.Kind {
	if reExceptionHeader.MatchString(cleaned) && reExceptionFrame.MatchString(cleaned) {
		return model.KindException
	}

	if reBuildDiagnostic.MatchString(cleaned) {
		return model.KindBuild
	}

	lower := strings.ToLower(cleaned)

	if containsAny(lower, testSignals) {
		return model.KindTest
	}
	if containsAny(lower, buildSignals) {
		return model.KindBuild
	}

	return model.KindGeneric
}

func containsAny(haystack string, needles []string) bool {
	for _, n := range needles {
		if strings.Contains(haystack, n) {
			return true
		}
	}
	return false
}

// Capture bounds, sanitises and classifies raw captured bytes.
//
// This is the whole public surface of the package, and it is a pure function:
// no file access, no stdin, no clock. cmd/ reads the bytes and hands them here.
func Capture(raw string) model.CapturedOutput {
	capped, notices := applyCaps(raw)
	cleaned := sanitize(capped)

	return model.CapturedOutput{
		Raw:         capped,
		Cleaned:     cleaned,
		Kind:        classify(cleaned),
		CapsApplied: notices,
	}
}
