package model

// SchemaVersion is the version of the JSON output contract in
// contracts/analysis-output.schema.json. Bumped on any breaking change.
const SchemaVersion = 1

// Encoding names how a source file's bytes were decoded.
//
// Values are wire data and must stay snake_case.
type Encoding string

// Encodings the source reader recognises. Fallback means the bytes were not
// valid UTF-8 and were mapped byte-to-rune so the window still renders --
// lossy but readable beats an error when a developer needs to see their code.
const (
	EncodingUTF8     Encoding = "utf8"
	EncodingUTF8BOM  Encoding = "utf8-bom"
	EncodingUTF16LE  Encoding = "utf16le"
	EncodingUTF16BE  Encoding = "utf16be"
	EncodingFallback Encoding = "fallback"
)

// SourceLine is one numbered line of source within a window.
//
// Text is redacted before display or serialisation.
type SourceLine struct {
	Number int    `json:"number"`
	Text   string `json:"text"`
}

// CodeWindow is the source around a resolved user-code frame.
//
// Only user-code frames get one: reading a window for framework code would be
// noise the developer did not write and cannot change.
type CodeWindow struct {
	FrameOrdinal int `json:"frame_ordinal"`

	// Path preserves the on-disk casing, not the case-folded form the index
	// uses for lookup.
	Path string `json:"path"`

	StartLine int `json:"start_line"`
	EndLine   int `json:"end_line"`

	// FocusLine is the failing line, marked distinctly when rendered (FR-016).
	FocusLine int `json:"focus_line"`

	Lines []SourceLine `json:"lines"`

	// BeyondEOF means FocusLine exceeds the file's length -- the file was
	// edited after the crash. The window shows the file's tail instead of
	// failing (FR-015).
	BeyondEOF bool `json:"beyond_eof"`

	Encoding Encoding `json:"encoding"`
}

// RedactionKind names a category of secret that can be masked.
//
// Values are wire data and must stay snake_case.
type RedactionKind string

// The seven patterns masked in V1. The user-editable deny list is Week 2.
const (
	RedactionConnectionString RedactionKind = "connection_string"
	RedactionBearerToken      RedactionKind = "bearer_token"
	RedactionAPIKey           RedactionKind = "api_key"
	RedactionURLCredentials   RedactionKind = "url_credentials"
	RedactionPrivateKey       RedactionKind = "private_key"
	RedactionJWT              RedactionKind = "jwt"
	RedactionCloudKey         RedactionKind = "cloud_key"
)

// RedactionReport is proof of what was withheld.
//
// Count is reported even when zero, so "nothing was withheld" is an
// affirmative statement rather than an absence the reader has to infer.
type RedactionReport struct {
	Count  int                   `json:"count"`
	ByKind map[RedactionKind]int `json:"by_kind"`
}

// AnalysisResult is the root of everything Backstory produces for one case.
type AnalysisResult struct {
	SchemaVersion int     `json:"schema_version"`
	Project       Project `json:"project"`
	Kind          Kind    `json:"kind"`
	Error         *Error  `json:"error,omitempty"`

	Frames  []Frame      `json:"frames"`
	Windows []CodeWindow `json:"windows"`

	Redaction RedactionReport `json:"redaction"`
	Notices   []CapNotice     `json:"notices"`

	// ResolvedCount drives the exit code: zero means exit 1 (FR-021).
	ResolvedCount int `json:"resolved_count"`
}

// Validate checks every frame invariant and that ResolvedCount agrees with the
// frames. Used by tests and by the JSON renderer before it writes.
func (r *AnalysisResult) Validate() error {
	resolved := 0
	for i := range r.Frames {
		if err := r.Frames[i].Validate(); err != nil {
			return err
		}
		if r.Frames[i].Resolved() {
			resolved++
		}
	}
	if resolved != r.ResolvedCount {
		return &InvariantError{
			Ordinal: -1,
			Detail:  "resolved_count disagrees with the frames it counts",
		}
	}
	return nil
}
