package corpus

import (
	"path/filepath"
	"testing"
)

// corpusRoot is the sample directory, relative to this package.
const corpusRoot = "../../testdata/corpus"

// fakeRoot is the project root samples resolve against. Nothing is read from
// disk under it -- the manifest index supplies the tree -- so it need not
// exist.
const fakeRoot = "/project"

// TestCorpus is the SC-003 accuracy gate.
//
// Every admissible sample must resolve its top user frame to the file and line
// a human confirmed. The threshold is 95% across at least 30 samples; the test
// reports its own shortfall rather than silently passing on a thin corpus,
// because a gate that passes with six samples is not a gate.
func TestCorpus(t *testing.T) {
	samples, err := Load(corpusRoot)
	if err != nil {
		t.Fatalf("load corpus: %v", err)
	}

	const (
		requiredSamples  = 30
		requiredAccuracy = 0.95
	)

	admissible, correct := 0, 0

	for _, s := range samples {
		if !s.Admissible() {
			t.Logf("skipping %s: not human-confirmed", s.Name)
			continue
		}
		admissible++

		t.Run(s.Name, func(t *testing.T) {
			frames := s.Run(fakeRoot)
			top := TopResolved(frames)
			want := s.Expectation.TopUserFrame

			if want == nil {
				if top != nil {
					t.Errorf("expected nothing to resolve, got %s", *top.ResolvedPath)
					return
				}
				correct++
				return
			}

			if top == nil {
				t.Errorf("expected %s:%d, nothing resolved", want.Path, want.Line)
				return
			}

			gotPath := RelativePath(fakeRoot, *top.ResolvedPath)
			gotLine := 0
			if top.Line != nil {
				gotLine = *top.Line
			}

			if gotPath != filepath.ToSlash(want.Path) || gotLine != want.Line {
				t.Errorf("top user frame = %s:%d, want %s:%d",
					gotPath, gotLine, want.Path, want.Line)
				return
			}
			correct++
		})
	}

	accuracy := 0.0
	if admissible > 0 {
		accuracy = float64(correct) / float64(admissible)
	}
	t.Logf("corpus: %d/%d correct (%.1f%%) across %d admissible samples",
		correct, admissible, accuracy*100, admissible)

	if admissible < requiredSamples {
		t.Errorf("SC-003 NOT MET: corpus has %d admissible samples, needs %d. "+
			"Add real traces from production failures; synthetic samples are inadmissible.",
			admissible, requiredSamples)
	}
	if admissible > 0 && accuracy < requiredAccuracy {
		t.Errorf("SC-003 NOT MET: accuracy %.1f%%, needs %.0f%%",
			accuracy*100, requiredAccuracy*100)
	}
}

// TestEveryFrameAccountedFor asserts the invariant that gives the output its
// honesty: each frame is either resolved or carries a reason, never neither
// and never both.
func TestEveryFrameAccountedFor(t *testing.T) {
	samples, err := Load(corpusRoot)
	if err != nil {
		t.Fatalf("load corpus: %v", err)
	}

	for _, s := range samples {
		t.Run(s.Name, func(t *testing.T) {
			frames := s.Run(fakeRoot)
			if len(frames) == 0 {
				t.Fatal("no frames parsed")
			}

			for i := range frames {
				if err := frames[i].Validate(); err != nil {
					t.Errorf("frame %d: %v", i, err)
				}
			}
		})
	}
}
