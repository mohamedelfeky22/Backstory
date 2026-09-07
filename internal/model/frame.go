package model

// MaxErrorChainDepth bounds how far an inner-exception chain is followed.
// Depth is capped for the same reason input is: nothing derived from captured
// text may be unbounded.
const MaxErrorChainDepth = 16

// Error is an exception type and message, chained through Inner for the
// "--->" sequences .NET emits for inner exceptions.
//
// Message is redacted before it is ever displayed or serialised.
type Error struct {
	Type    string `json:"type"`
	Message string `json:"message"`
	Inner   *Error `json:"inner,omitempty"`
}

// UnresolvedReason explains why a frame could not be mapped to a real file.
//
// Values are wire data and must stay snake_case exactly as the schema defines
// them. Do not rename these to match Go style.
type UnresolvedReason string

// The four reasons a frame stays unresolved. Every unresolved frame carries
// exactly one, so no frame can vanish without an account of why (FR-013).
const (
	// ReasonNoFileInfo means the frame carried no path or line at all --
	// typically a release build without debug symbols.
	ReasonNoFileInfo UnresolvedReason = "no_file_info"

	// ReasonAmbiguous means several project files tied at the longest suffix
	// match. Backstory refuses to guess: a wrong file that looks right sends
	// the developer, and later the agent, to source that never ran.
	ReasonAmbiguous UnresolvedReason = "ambiguous"

	// ReasonNotInProject means the filename is absent from the index --
	// framework or third-party code.
	ReasonNotInProject UnresolvedReason = "not_in_project"

	// ReasonFileUnreadable means a path matched but could not be opened.
	ReasonFileUnreadable UnresolvedReason = "file_unreadable"
)

// Frame is one entry in a stack trace, and the centre of gravity of the
// analysis.
//
// The invariant that matters: ResolvedPath and UnresolvedReason are mutually
// exclusive and jointly exhaustive. Exactly one is set on every frame. See
// Resolved and Validate.
type Frame struct {
	// Ordinal is the position in the trace, preserving input order (FR-006).
	Ordinal int `json:"ordinal"`

	// Raw is the original line, verbatim (FR-008).
	Raw string `json:"raw"`

	// Symbol is the readable declaring symbol, demangled where the compiler
	// generated the name (FR-007).
	Symbol string `json:"symbol"`

	// RawSymbol is the pre-demangling form, kept so demangling stays checkable.
	RawSymbol string `json:"raw_symbol"`

	// FileRef and Line are exactly as they appeared in the trace, which may be
	// an absolute path from another machine entirely.
	FileRef *string `json:"file_ref"`
	Line    *int    `json:"line"`

	// ResolvedPath is the absolute path on this machine, once mapped.
	ResolvedPath *string `json:"resolved_path"`

	// IsUserCode is derived: true if and only if ResolvedPath is set. It is
	// never assigned independently -- resolution is the classifier (R4).
	IsUserCode bool `json:"is_user_code"`

	// UnresolvedReason is set if and only if ResolvedPath is nil.
	UnresolvedReason *UnresolvedReason `json:"unresolved_reason"`
}

// Resolved reports whether the frame mapped to a real file in the project.
func (f *Frame) Resolved() bool {
	return f.ResolvedPath != nil
}

// Validate checks the frame invariant: exactly one of ResolvedPath and
// UnresolvedReason is set, and IsUserCode agrees with which.
//
// This is Principle VII expressed structurally. A violation is a programmer
// error, so callers treat a non-nil result as a bug rather than bad input.
func (f *Frame) Validate() error {
	switch {
	case f.ResolvedPath != nil && f.UnresolvedReason != nil:
		return &InvariantError{Ordinal: f.Ordinal, Detail: "both resolved_path and unresolved_reason are set"}
	case f.ResolvedPath == nil && f.UnresolvedReason == nil:
		return &InvariantError{Ordinal: f.Ordinal, Detail: "neither resolved_path nor unresolved_reason is set"}
	case f.ResolvedPath != nil && !f.IsUserCode:
		return &InvariantError{Ordinal: f.Ordinal, Detail: "resolved frame is not marked as user code"}
	case f.ResolvedPath == nil && f.IsUserCode:
		return &InvariantError{Ordinal: f.Ordinal, Detail: "unresolved frame is marked as user code"}
	}
	return nil
}

// InvariantError reports a violation of the frame invariant.
type InvariantError struct {
	Ordinal int
	Detail  string
}

func (e *InvariantError) Error() string {
	return "frame invariant violated at ordinal " + itoa(e.Ordinal) + ": " + e.Detail
}

// itoa avoids pulling strconv into the domain for one call site.
func itoa(n int) string {
	if n == 0 {
		return "0"
	}
	neg := n < 0
	if neg {
		n = -n
	}
	var buf [20]byte
	i := len(buf)
	for n > 0 {
		i--
		buf[i] = byte('0' + n%10)
		n /= 10
	}
	if neg {
		i--
		buf[i] = '-'
	}
	return string(buf[i:])
}
