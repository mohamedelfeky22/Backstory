package dotnet

import "testing"

// Every trace below is real output captured from a .NET 10 runtime, not
// hand-written. Where reality contradicted the design research it was the
// research that got corrected -- see the async case.

func TestParseFrameLine(t *testing.T) {
	cases := []struct {
		name       string
		line       string
		wantSymbol string
		wantFile   string
		wantLine   int
		wantOK     bool
	}{
		{
			name:       "plain frame with location",
			line:       `   at MyApp.Services.OrderService.Process(Order order) in C:\build\src\Services\OrderService.cs:line 18`,
			wantSymbol: "MyApp.Services.OrderService.Process",
			wantFile:   `C:\build\src\Services\OrderService.cs`,
			wantLine:   18,
			wantOK:     true,
		},
		{
			name:       "generic parameter with backtick arity",
			line:       "   at Program.Run(String name, Func`1 f) in /src/Program.cs:line 25",
			wantSymbol: "Program.Run",
			wantFile:   "/src/Program.cs",
			wantLine:   25,
			wantOK:     true,
		},
		{
			name:       "local function with mangled parameter type",
			line:       `   at MyApp.Services.OrderService.<WithLocal>g__inner|3_0(<>c__DisplayClass3_0&) in /src/OrderService.cs:line 31`,
			wantSymbol: `MyApp.Services.OrderService.<WithLocal>g__inner|3_0`,
			wantFile:   "/src/OrderService.cs",
			wantLine:   31,
			wantOK:     true,
		},
		{
			name:       "no debug symbols leaves location empty",
			line:       "   at System.Linq.Enumerable.First[TSource](IEnumerable`1 source)",
			wantSymbol: "System.Linq.Enumerable.First[TSource]",
			wantOK:     true,
		},
		{
			// The keyword is a resource string and is translated on a
			// localised runtime, so nothing may depend on it being English.
			name:       "localised separator and line keyword",
			line:       `   bei MyApp.OrderService.Process(Order o) in C:\src\OrderService.cs:Zeile 18`,
			wantSymbol: "MyApp.OrderService.Process",
			wantFile:   `C:\src\OrderService.cs`,
			wantLine:   18,
			wantOK:     true,
		},
		{name: "separator line is not a frame", line: "   --- End of inner exception stack trace ---"},
		{name: "header is not a frame", line: "System.NullReferenceException: Object reference not set."},
		{name: "blank line is not a frame", line: ""},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got, ok := parseFrameLine(tc.line)
			if ok != tc.wantOK {
				t.Fatalf("ok = %v, want %v", ok, tc.wantOK)
			}
			if !ok {
				return
			}
			if got.symbol != tc.wantSymbol {
				t.Errorf("symbol = %q, want %q", got.symbol, tc.wantSymbol)
			}
			if got.file != tc.wantFile {
				t.Errorf("file = %q, want %q", got.file, tc.wantFile)
			}
			if got.line != tc.wantLine {
				t.Errorf("line = %d, want %d", got.line, tc.wantLine)
			}
		})
	}
}

func TestDemangle(t *testing.T) {
	cases := []struct {
		name, symbol, want, wantNote string
	}{
		{
			name:     "lambda in a display class",
			symbol:   "Program.<>c__DisplayClass0_0.<Main>b__0",
			want:     "Program.Main",
			wantNote: "lambda",
		},
		{
			name:     "cached static lambda",
			symbol:   "MyApp.Service.<>c.<Handle>b__4_0",
			want:     "MyApp.Service.Handle",
			wantNote: "lambda",
		},
		{
			name:     "local function keeps both names",
			symbol:   "MyApp.OrderService.<WithLocal>g__inner|3_0",
			want:     "MyApp.OrderService.WithLocal.inner",
			wantNote: "local function",
		},
		{
			// .NET 10 usually unwinds this before printing, but .NET Framework
			// and some capture paths still produce it.
			name:     "async state machine drops MoveNext",
			symbol:   "MyApp.OrderService.<ProcessAsync>d__12.MoveNext",
			want:     "MyApp.OrderService.ProcessAsync",
			wantNote: "async",
		},
		{name: "plain symbol is untouched", symbol: "MyApp.OrderService.Process", want: "MyApp.OrderService.Process"},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got, note := demangle(tc.symbol)
			if got != tc.want {
				t.Errorf("symbol = %q, want %q", got, tc.want)
			}
			if note != tc.wantNote {
				t.Errorf("note = %q, want %q", note, tc.wantNote)
			}
		})
	}
}

func TestParseInnerExceptionChain(t *testing.T) {
	trace := `System.InvalidOperationException: checkout failed
 ---> System.NullReferenceException: Object reference not set to an instance of an object.
   at MyApp.OrderService.Process(Order order) in /src/OrderService.cs:line 18
   --- End of inner exception stack trace ---
   at MyApp.OrderService.Wrapped(Order order) in /src/OrderService.cs:line 46`

	got := Parse(trace)

	if got.Err == nil {
		t.Fatal("no error parsed")
	}
	if got.Err.Type != "System.InvalidOperationException" {
		t.Errorf("outer type = %q", got.Err.Type)
	}
	if got.Err.Inner == nil || got.Err.Inner.Type != "System.NullReferenceException" {
		t.Errorf("inner exception not linked")
	}
	if len(got.Frames) != 2 {
		t.Fatalf("frames = %d, want 2", len(got.Frames))
	}
	// The deepest frame threw, and it appears first.
	if got.Frames[0].Ordinal != 0 || *got.Frames[0].Line != 18 {
		t.Errorf("first frame should be the throw site at line 18")
	}
}
