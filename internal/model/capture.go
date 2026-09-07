package model

// Kind classifies what sort of output was captured (FR-004).
//
// Values are wire data and must stay snake_case.
type Kind string

// The four kinds of captured output V1 recognises.
const (
	KindException Kind = "exception"
	KindBuild     Kind = "build"
	KindTest      Kind = "test"
	KindGeneric   Kind = "generic"
)

// Cap names an input limit that can fire (FR-027).
//
// Values are wire data and must stay snake_case.
type Cap string

// The five caps. Each exists because Principle VIII requires that no single
// crafted line can dominate the output, and because unbounded input is an
// unbounded memory path.
const (
	CapTotalInput  Cap = "total_input"
	CapLineLength  Cap = "line_length"
	CapFrameCount  Cap = "frame_count"
	CapWindowCount Cap = "window_count"
	CapFileSize    Cap = "file_size"
)

// Cap limits. Enforced inside the pipeline rather than at the entrypoint, so
// every caller inherits them.
const (
	LimitTotalInputBytes = 10 << 20 // 10 MB
	LimitLineLengthBytes = 4 << 10  // 4 KB
	LimitFrameCount      = 512
	LimitWindowCount     = 25
	LimitFileSizeBytes   = 5 << 20 // 5 MB
)

// CapNotice records that a cap fired.
//
// Caps are never applied silently. A truncated analysis that says it was
// truncated is honest; one that does not is misleading (Principle VII).
type CapNotice struct {
	Cap    Cap    `json:"cap"`
	Limit  int    `json:"limit"`
	Detail string `json:"detail"`
}

// CapturedOutput is one block of text handed to Backstory.
//
// Raw is retained in full so a developer can always check what was parsed
// against what they supplied (FR-008). Cleaned has ANSI escapes and control
// characters stripped (FR-009).
type CapturedOutput struct {
	Raw         string
	Cleaned     string
	Kind        Kind
	CapsApplied []CapNotice
}
