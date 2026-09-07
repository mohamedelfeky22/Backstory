package redact

import (
	"regexp"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// pattern pairs a secret shape with the kind it is reported as.
type pattern struct {
	kind model.RedactionKind
	re   *regexp.Regexp
}

// patterns are applied in order, most specific first.
//
// Ordering matters: a JWT inside an Authorization header should be reported as
// a bearer token, and a private key block should be consumed whole before any
// substring of it matches something narrower.
var patterns = []pattern{
	{
		kind: model.RedactionPrivateKey,
		re:   regexp.MustCompile(`(?s)-----BEGIN [A-Z ]*PRIVATE KEY-----.*?-----END [A-Z ]*PRIVATE KEY-----`),
	},
	{
		kind: model.RedactionBearerToken,
		re:   regexp.MustCompile(`(?i)\bbearer\s+[A-Za-z0-9\-._~+/]{8,}={0,2}`),
	},
	{
		kind: model.RedactionJWT,
		re:   regexp.MustCompile(`\beyJ[A-Za-z0-9_-]{4,}\.eyJ[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]+`),
	},
	{
		kind: model.RedactionURLCredentials,
		re:   regexp.MustCompile(`\b[a-zA-Z][a-zA-Z0-9+.\-]*://[^\s:/@]+:[^\s:/@]+@`),
	},
	{
		kind: model.RedactionConnectionString,
		re:   regexp.MustCompile(`(?i)\b(?:password|pwd)\s*=\s*[^;\s"']+`),
	},
	{
		kind: model.RedactionCloudKey,
		re:   regexp.MustCompile(`\b(?:AKIA|ASIA|AGPA|AIDA)[0-9A-Z]{12,20}\b`),
	},
	{
		kind: model.RedactionAPIKey,
		re:   regexp.MustCompile(`(?i)\b(?:api[_-]?key|apikey|secret[_-]?key|access[_-]?token)\s*[:=]\s*["']?[A-Za-z0-9\-_]{12,}["']?`),
	},
	{
		kind: model.RedactionAPIKey,
		re:   regexp.MustCompile(`\b(?:sk-[A-Za-z0-9]{16,}|ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[baprs]-[A-Za-z0-9\-]{10,})`),
	},
}

// Redactor masks secrets and keeps a running count of what it withheld.
//
// One Redactor is used for a whole analysis so the report covers everything
// displayed, wherever it came from -- error messages, source windows, frame
// text. There is deliberately no way to disable it: Principle VIII admits no
// exception, so the type offers no bypass to misuse.
type Redactor struct {
	counts map[model.RedactionKind]int
}

// New returns a Redactor with an empty report.
func New() *Redactor {
	return &Redactor{counts: make(map[model.RedactionKind]int)}
}

// Text masks every secret in s and records what was masked.
//
// Values are replaced by a visible typed marker such as "[redacted: jwt]",
// never removed. Principle VII requires the developer to be able to see that
// something was withheld -- silent removal would leave them reading source
// that does not match what is on disk without knowing why.
func (r *Redactor) Text(s string) string {
	if s == "" {
		return s
	}

	for _, p := range patterns {
		s = p.re.ReplaceAllStringFunc(s, func(match string) string {
			r.counts[p.kind]++
			return "[redacted: " + string(p.kind) + "]"
		})
	}
	return s
}

// Lines masks a slice of source lines in place and returns it.
func (r *Redactor) Lines(lines []model.SourceLine) []model.SourceLine {
	for i := range lines {
		lines[i].Text = r.Text(lines[i].Text)
	}
	return lines
}

// Report returns what was withheld.
//
// The count is reported even when zero so "nothing was withheld" is an
// affirmative statement rather than an absence the reader has to infer.
func (r *Redactor) Report() model.RedactionReport {
	total := 0
	for _, n := range r.counts {
		total += n
	}

	return model.RedactionReport{
		Count:  total,
		ByKind: r.counts,
	}
}
