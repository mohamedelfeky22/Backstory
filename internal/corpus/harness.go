package corpus

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/capture"
	"github.com/mohamedelfeky22/Backstory/internal/index"
	"github.com/mohamedelfeky22/Backstory/internal/model"
	"github.com/mohamedelfeky22/Backstory/internal/parse/dotnet"
	"github.com/mohamedelfeky22/Backstory/internal/parse/generic"
	"github.com/mohamedelfeky22/Backstory/internal/resolve"
)

// Expectation is the human-confirmed answer for one sample.
type Expectation struct {
	Source       string    `json:"source"`
	ConfirmedBy  string    `json:"confirmedBy"`
	Kind         string    `json:"kind"`
	ErrorType    string    `json:"errorType"`
	TopUserFrame *TopFrame `json:"topUserFrame"`
	Notes        string    `json:"notes"`
}

// TopFrame is the frame SC-003 measures: the first frame that should resolve
// into the developer's own code.
//
// Nil means the correct answer is that nothing resolves. Those samples matter
// as much as the positive ones -- SC-008 requires a clear result rather than a
// crash, and a corpus with no negative cases cannot test it.
type TopFrame struct {
	Path   string `json:"path"`
	Line   int    `json:"line"`
	Symbol string `json:"symbol"`
}

// Sample is one loaded corpus directory.
type Sample struct {
	Name        string
	Trace       string
	Manifest    []string
	Expectation Expectation
}

// Load reads every sample directory under root.
//
// Samples are returned in sorted order so a corpus run reports the same way
// every time.
func Load(root string) ([]Sample, error) {
	entries, err := os.ReadDir(root)
	if err != nil {
		return nil, fmt.Errorf("read corpus directory %s: %w", root, err)
	}

	var samples []Sample
	for _, e := range entries {
		if !e.IsDir() {
			continue
		}

		sample, err := loadSample(filepath.Join(root, e.Name()))
		if err != nil {
			return nil, err
		}
		samples = append(samples, sample)
	}

	sort.Slice(samples, func(i, j int) bool { return samples[i].Name < samples[j].Name })
	return samples, nil
}

func loadSample(dir string) (Sample, error) {
	name := filepath.Base(dir)

	trace, err := os.ReadFile(filepath.Join(dir, "trace.txt"))
	if err != nil {
		return Sample{}, fmt.Errorf("sample %s: %w", name, err)
	}

	manifest, err := os.ReadFile(filepath.Join(dir, "project.txt"))
	if err != nil {
		return Sample{}, fmt.Errorf("sample %s: %w", name, err)
	}

	expectedRaw, err := os.ReadFile(filepath.Join(dir, "expected.json"))
	if err != nil {
		return Sample{}, fmt.Errorf("sample %s: %w", name, err)
	}

	var expectation Expectation
	if err := json.Unmarshal(expectedRaw, &expectation); err != nil {
		return Sample{}, fmt.Errorf("sample %s: parse expected.json: %w", name, err)
	}

	return Sample{
		Name:        name,
		Trace:       string(trace),
		Manifest:    index.ParseManifest(string(manifest)),
		Expectation: expectation,
	}, nil
}

// Run analyses a sample through the production pipeline.
//
// The only substitution is the index: a path manifest stands in for a
// filesystem walk, through the same Lookup code the real walk feeds. Parsing,
// resolution and the ambiguity refusal are all genuinely exercised.
func (s *Sample) Run(root string) []model.Frame {
	ix := index.NewFromManifest(root, s.Manifest)
	captured := capture.Capture(s.Trace)

	var frames []model.Frame
	if captured.Kind == model.KindException {
		frames = dotnet.Parse(captured.Cleaned).Frames
	} else {
		frames = generic.Extract(captured.Cleaned)
	}

	return resolve.Frames(ix, frames)
}

// TopResolved returns the first frame that resolved into the project, which is
// what SC-003 measures.
func TopResolved(frames []model.Frame) *model.Frame {
	for i := range frames {
		if frames[i].Resolved() {
			return &frames[i]
		}
	}
	return nil
}

// RelativePath converts a resolved absolute path back to a project-relative
// slash path so it can be compared with the expectation.
func RelativePath(root, absolute string) string {
	rel, err := filepath.Rel(root, absolute)
	if err != nil {
		return absolute
	}
	return filepath.ToSlash(rel)
}

// Admissible reports whether a sample counts toward SC-003.
//
// Only human-confirmed samples from real failures qualify. Padding the corpus
// with generated traces would make the gate confirm nothing beyond the
// parser agreeing with itself.
func (s *Sample) Admissible() bool {
	return strings.EqualFold(s.Expectation.ConfirmedBy, "human")
}
