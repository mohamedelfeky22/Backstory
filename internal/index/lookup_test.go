package index

import "testing"

func TestLookupSmoke(t *testing.T) {
	ix := NewFromManifest("/proj", []string{
		"src/Services/OrderService.cs",
		"src/Controllers/OrderController.cs",
		"src/Program.cs",
		"tests/Program.cs",
	})
	cases := []struct {
		name, ref, wantPath string
		wantOutcome         Outcome
	}{
		{"build path remap", `C:\build\agent\_work\src\Services\OrderService.cs`, "src/Services/OrderService.cs", Found},
		{"ambiguous filename", `D:\x\Program.cs`, "", Ambiguous},
		{"disambiguated by parent", `D:\x\tests\Program.cs`, "tests/Program.cs", Found},
		{"not in project", `C:\framework\Widget.cs`, "", NotFound},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got, outcome := ix.Lookup(tc.ref)
			if outcome != tc.wantOutcome || got != tc.wantPath {
				t.Fatalf("Lookup(%q) = (%q, %v), want (%q, %v)", tc.ref, got, outcome, tc.wantPath, tc.wantOutcome)
			}
		})
	}
}
