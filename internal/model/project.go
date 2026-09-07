package model

// Language identifies the programming language detected at a project root.
//
// Values are wire data: they appear in JSON output and must stay snake_case.
type Language string

// Languages Backstory can name. Detection is best-effort and never fatal --
// an undetected language degrades to the generic parser (FR-002).
const (
	LanguageCSharp     Language = "csharp"
	LanguageGo         Language = "go"
	LanguageJavaScript Language = "javascript"
	LanguageTypeScript Language = "typescript"
	LanguagePython     Language = "python"
	LanguageJava       Language = "java"
	LanguageRust       Language = "rust"
)

// BuildSystem identifies how a project is built.
//
// Values are wire data and must stay snake_case.
type BuildSystem string

// Build systems Backstory can name.
const (
	BuildSystemDotnet BuildSystem = "dotnet"
	BuildSystemGoMod  BuildSystem = "go_mod"
	BuildSystemNpm    BuildSystem = "npm"
	BuildSystemMaven  BuildSystem = "maven"
	BuildSystemGradle BuildSystem = "gradle"
	BuildSystemCargo  BuildSystem = "cargo"
	BuildSystemPip    BuildSystem = "pip"
)

// Project is the developer's codebase: an absolute root plus what was detected
// about it. Established before any parsing happens.
//
// IsGitWorkingTree records the presence of a working tree only. No git command
// is ever executed to determine it -- Principle VI forbids running project
// commands, and .git is right there on disk.
type Project struct {
	Root             string       `json:"root"`
	IsGitWorkingTree bool         `json:"is_git_working_tree"`
	DetectedLanguage *Language    `json:"detected_language"`
	BuildSystem      *BuildSystem `json:"build_system"`

	// IndexedFileCount is surfaced so a suspiciously small index is visible.
	// A near-zero count almost always means the skip list ate the project.
	IndexedFileCount int `json:"indexed_file_count"`
}
