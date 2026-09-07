package dotnet

import (
	"regexp"
	"strings"
)

// The shapes Roslyn generates for code that has no name of its own.
//
// Each captures the identifier the developer actually wrote, which is always
// the part between the angle brackets.
var (
	// <>c and <>c__DisplayClass4_0 -- the holder a closure lives in. Carries
	// no information a developer wants, so it is dropped entirely.
	reClosureHolder = regexp.MustCompile(`^<>c(?:__DisplayClass[\w]*)?$`)

	// <WithLambda>b__0 -- a lambda declared inside WithLambda.
	reLambda = regexp.MustCompile(`^<(\w+)>b__[\w]+$`)

	// <WithLocal>g__inner|3_0 -- the local function "inner" inside WithLocal.
	reLocalFunc = regexp.MustCompile(`^<(\w+)>g__(\w+)\|[\w]+$`)

	// <ProcessAsync>d__12 -- an async or iterator state machine.
	reStateMachine = regexp.MustCompile(`^<(\w+)>d__\d+$`)

	// <>f__AnonymousType0 -- an anonymous type.
	reAnonType = regexp.MustCompile(`^<>f__AnonymousType\w*$`)
)

// demangle rewrites a symbol so it names what the developer wrote.
//
// Without this, generated frames read as MoveNext() or b__0(), which tells a
// developer nothing and would carry straight into the Week 2 brief.
//
// Demangling affects the displayed symbol only. The compiler still emits the
// original file and line for these frames, so a miss here costs readability
// and never correctness -- which is the right way round for a guess to fail.
//
// Returns the readable symbol and a short note naming the construct, empty
// when the symbol was already plain.
func demangle(symbol string) (string, string) {
	if !strings.ContainsAny(symbol, "<>|") {
		return symbol, ""
	}

	segments := strings.Split(symbol, ".")
	out := make([]string, 0, len(segments))
	note := ""

	for i := 0; i < len(segments); i++ {
		seg := segments[i]

		switch {
		case reClosureHolder.MatchString(seg), reAnonType.MatchString(seg):
			// The holder adds nothing; the lambda segment that follows
			// carries the name.
			continue

		case reLambda.MatchString(seg):
			out = append(out, reLambda.FindStringSubmatch(seg)[1])
			note = "lambda"

		case reLocalFunc.MatchString(seg):
			m := reLocalFunc.FindStringSubmatch(seg)
			out = append(out, m[1], m[2])
			note = "local function"

		case reStateMachine.MatchString(seg):
			out = append(out, reStateMachine.FindStringSubmatch(seg)[1])
			note = "async"
			// The state machine's MoveNext is machinery, not the developer's
			// method, so it is dropped when it follows.
			if i+1 < len(segments) && segments[i+1] == "MoveNext" {
				i++
			}

		default:
			out = append(out, seg)
		}
	}

	if len(out) == 0 {
		return symbol, ""
	}
	return strings.Join(out, "."), note
}
