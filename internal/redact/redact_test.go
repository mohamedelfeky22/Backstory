package redact

import (
	"strings"
	"testing"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// TestMasksSecrets covers SC-009 and Principle VIII.
//
// Every case is a shape that genuinely appears in source a developer might
// paste. Masking is visible rather than silent (Principle VII): the value is
// replaced by a typed marker, never removed, so the reader can see that
// something was withheld and judge whether the analysis is still trustworthy.
func TestMasksSecrets(t *testing.T) {
	cases := []struct {
		name, input string
		wantKind    model.RedactionKind
	}{
		{"connection string password", `"Server=db;User Id=sa;Password=hunter2Secret;"`, model.RedactionConnectionString},
		{"jwt", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dBjftJeZ4CVPmB92K27uhbUJU1p1r", model.RedactionJWT},
		{"aws access key", "AKIAIOSFODNN7EXAMPLE", model.RedactionCloudKey},
		{"bearer token", "Authorization: Bearer abcdef1234567890xyz", model.RedactionBearerToken},
		{"url credentials", "postgres://admin:s3cret@db.internal:5432/app", model.RedactionURLCredentials},
		{"private key block", "-----BEGIN RSA PRIVATE KEY-----\nMIIabc\n-----END RSA PRIVATE KEY-----", model.RedactionPrivateKey},
		{"api key assignment", `apiKey = "sk-abcdefghijklmnopqrstuvwx"`, model.RedactionAPIKey},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			r := New()
			got := r.Text(tc.input)

			if !strings.Contains(got, "[redacted:") {
				t.Fatalf("nothing masked in %q", got)
			}
			report := r.Report()
			if report.Count == 0 {
				t.Fatal("mask applied but not counted")
			}
			if report.ByKind[tc.wantKind] == 0 {
				t.Errorf("kind = %v, want %v", report.ByKind, tc.wantKind)
			}
		})
	}
}

// TestLeavesOrdinaryCodeAlone guards the other failure mode. A redactor that
// masks ordinary source is worse than useless -- it hides the answer.
func TestLeavesOrdinaryCodeAlone(t *testing.T) {
	code := `var customer = _repo.Find(order.CustomerId);
return customer.Address.PostCode;`

	r := New()
	if got := r.Text(code); got != code {
		t.Errorf("ordinary code was altered:\n%s", got)
	}
	if r.Report().Count != 0 {
		t.Errorf("count = %d, want 0", r.Report().Count)
	}
}

// TestReportsZeroAffirmatively: "nothing was withheld" is stated, not implied.
func TestReportsZeroAffirmatively(t *testing.T) {
	report := New().Report()
	if report.Count != 0 || report.ByKind == nil {
		t.Errorf("empty report should carry a zero count and a non-nil map, got %+v", report)
	}
}
