package generic

import "testing"

// TestExtractPathLine covers FR-017 across the shapes real toolchains emit.
func TestExtractPathLine(t *testing.T) {
	cases := []struct {
		name, input, wantFile string
		wantLine, wantCount   int
	}{
		{"posix path with column", "src/app.js:42:8: error: unexpected token", "src/app.js", 42, 1},
		{"msbuild style parens", `src\App.vue(17,3): error CS1002: ; expected`, `src\App.vue`, 17, 1},
		{"windows absolute", `C:\proj\src\Main.py:88: IndentationError`, `C:\proj\src\Main.py`, 88, 1},
		{"absolute posix", "/home/u/main.py:12: SyntaxError", "/home/u/main.py", 12, 1},
		{"duplicates collapse", "a/b.go:3: x\na/b.go:3: x\na/b.go:3: x", "a/b.go", 3, 1},
		{"no references", "everything is fine", "", 0, 0},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			frames := Extract(tc.input)
			if len(frames) != tc.wantCount {
				t.Fatalf("frames = %d, want %d", len(frames), tc.wantCount)
			}
			if tc.wantCount == 0 {
				return
			}
			if *frames[0].FileRef != tc.wantFile {
				t.Errorf("file = %q, want %q", *frames[0].FileRef, tc.wantFile)
			}
			if *frames[0].Line != tc.wantLine {
				t.Errorf("line = %d, want %d", *frames[0].Line, tc.wantLine)
			}
		})
	}
}
