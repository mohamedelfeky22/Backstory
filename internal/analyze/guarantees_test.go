package analyze

import (
	"crypto/sha256"
	"encoding/hex"
	"io/fs"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"github.com/mohamedelfeky22/Backstory/internal/render"
)

// The tests here verify constitutional guarantees rather than features. They
// are the reason a developer can hand Backstory a crash on a machine holding
// their real work.

const sampleTrace = `System.NullReferenceException: Object reference not set to an instance of an object.
   at MyApp.Services.OrderService.Process(Order order) in C:\build\agent\src\Services\OrderService.cs:line 4
   at System.Linq.Enumerable.First[T](IEnumerable` + "`" + `1 source)`

// newProject writes a small project to a temp directory and returns its root.
func newProject(t *testing.T) string {
	t.Helper()

	root := t.TempDir()
	mustWrite(t, filepath.Join(root, "src", "Services", "OrderService.cs"),
		"namespace MyApp.Services;\npublic class OrderService\n{\n    public string Process() => null.ToString();\n}\n")
	mustWrite(t, filepath.Join(root, "README.md"), "# fixture\n")
	return root
}

func mustWrite(t *testing.T, path, content string) {
	t.Helper()
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		t.Fatalf("mkdir: %v", err)
	}
	if err := os.WriteFile(path, []byte(content), 0o644); err != nil {
		t.Fatalf("write %s: %v", path, err)
	}
}

// TestDeterministic covers SC-007 and FR-026.
//
// Go randomises map iteration, so a collection rendered without an explicit
// sort produces different bytes on different runs. Determinism is what lets a
// developer trust that a second look at the same crash says the same thing.
func TestDeterministic(t *testing.T) {
	root := newProject(t)
	opts := Options{ProjectRoot: root, Input: sampleTrace, Context: 3}

	var runs []string
	for i := 0; i < 5; i++ {
		result, err := Run(opts)
		if err != nil {
			t.Fatalf("run %d: %v", i, err)
		}

		var b strings.Builder
		if err := render.JSON(&b, result); err != nil {
			t.Fatalf("render run %d: %v", i, err)
		}
		runs = append(runs, b.String())
	}

	for i := 1; i < len(runs); i++ {
		if runs[i] != runs[0] {
			t.Fatalf("run %d differs from run 0; output is not deterministic", i)
		}
	}
}

// TestNeverWrites covers SC-006 and Principle VI.
//
// Backstory reads a developer's source at the moment they are already having a
// bad day. Two tools writing to the same working tree, one without an approval
// flow, is a class of bug nobody should have to debug during an outage.
func TestNeverWrites(t *testing.T) {
	root := newProject(t)

	before := snapshot(t, root)
	if _, err := Run(Options{ProjectRoot: root, Input: sampleTrace, Context: 3}); err != nil {
		t.Fatalf("run: %v", err)
	}
	after := snapshot(t, root)

	if len(before) != len(after) {
		t.Fatalf("file count changed: %d -> %d", len(before), len(after))
	}
	for path, sum := range before {
		if after[path] != sum {
			t.Errorf("%s was modified", path)
		}
	}
}

// snapshot hashes every file under root.
func snapshot(t *testing.T, root string) map[string]string {
	t.Helper()

	sums := map[string]string{}
	err := filepath.WalkDir(root, func(path string, d fs.DirEntry, err error) error {
		if err != nil || d.IsDir() {
			return err
		}
		data, readErr := os.ReadFile(path)
		if readErr != nil {
			return readErr
		}
		sum := sha256.Sum256(data)
		sums[path] = hex.EncodeToString(sum[:])
		return nil
	})
	if err != nil {
		t.Fatalf("snapshot: %v", err)
	}
	return sums
}

// TestResolvesAcrossBuildPaths covers the remapping decision in research R3.
//
// The trace records C:\build\agent\src\..., which exists on no developer's
// machine. Matching on the longest shared trailing path segments is what makes
// a trace from CI, or from a colleague, usable at all.
func TestResolvesAcrossBuildPaths(t *testing.T) {
	root := newProject(t)

	result, err := Run(Options{ProjectRoot: root, Input: sampleTrace, Context: 3})
	if err != nil {
		t.Fatalf("run: %v", err)
	}

	if result.ResolvedCount != 1 {
		t.Fatalf("resolved %d frames, want 1", result.ResolvedCount)
	}
	if len(result.Windows) != 1 {
		t.Fatalf("windows = %d, want 1", len(result.Windows))
	}
	if result.Windows[0].FocusLine != 4 {
		t.Errorf("focus line = %d, want 4", result.Windows[0].FocusLine)
	}

	// The framework frame must be reported, not dropped.
	if len(result.Frames) != 2 {
		t.Fatalf("frames = %d, want 2", len(result.Frames))
	}
	if result.Frames[1].UnresolvedReason == nil {
		t.Error("framework frame has no unresolved reason")
	}
}

// TestEveryFrameAccountedFor is the invariant behind Principle VII: a frame is
// either resolved or carries a reason. It can never quietly disappear.
func TestEveryFrameAccountedFor(t *testing.T) {
	root := newProject(t)

	result, err := Run(Options{ProjectRoot: root, Input: sampleTrace, Context: 3})
	if err != nil {
		t.Fatalf("run: %v", err)
	}
	if err := result.Validate(); err != nil {
		t.Fatalf("result invariant violated: %v", err)
	}

	accounted := result.ResolvedCount
	for i := range result.Frames {
		if result.Frames[i].UnresolvedReason != nil {
			accounted++
		}
	}
	if accounted != len(result.Frames) {
		t.Errorf("accounted for %d of %d frames", accounted, len(result.Frames))
	}
}
