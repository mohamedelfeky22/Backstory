package project

import (
	"path/filepath"
	"strings"

	"github.com/mohamedelfeky22/Backstory/internal/model"
)

// marker ties a filename or extension at the project root to a stack.
type marker struct {
	// name matches an exact filename; ext matches any file with that
	// extension. Exactly one is set.
	name string
	ext  string

	language    model.Language
	buildSystem model.BuildSystem
}

// markers are checked in order, so the more specific entries come first.
// TypeScript before JavaScript, .sln before .csproj: both indicate .NET, but a
// solution file is the stronger signal that the root is the repository root.
var markers = []marker{
	{ext: ".sln", language: model.LanguageCSharp, buildSystem: model.BuildSystemDotnet},
	{ext: ".csproj", language: model.LanguageCSharp, buildSystem: model.BuildSystemDotnet},
	{name: "go.mod", language: model.LanguageGo, buildSystem: model.BuildSystemGoMod},
	{name: "Cargo.toml", language: model.LanguageRust, buildSystem: model.BuildSystemCargo},
	{name: "pom.xml", language: model.LanguageJava, buildSystem: model.BuildSystemMaven},
	{name: "build.gradle", language: model.LanguageJava, buildSystem: model.BuildSystemGradle},
	{name: "build.gradle.kts", language: model.LanguageJava, buildSystem: model.BuildSystemGradle},
	{name: "tsconfig.json", language: model.LanguageTypeScript, buildSystem: model.BuildSystemNpm},
	{name: "package.json", language: model.LanguageJavaScript, buildSystem: model.BuildSystemNpm},
	{name: "pyproject.toml", language: model.LanguagePython, buildSystem: model.BuildSystemPip},
	{name: "requirements.txt", language: model.LanguagePython, buildSystem: model.BuildSystemPip},
}

// detectStack identifies the language and build system from filenames at the
// project root (FR-002).
//
// Best-effort by design. Returning nil for both is a normal outcome, not a
// failure: an unidentified project still analyses through the generic parser,
// and guessing wrong would be worse than admitting ignorance.
func detectStack(names []string) (*model.Language, *model.BuildSystem) {
	for _, m := range markers {
		if !matchesAny(names, m) {
			continue
		}
		language, buildSystem := m.language, m.buildSystem
		return &language, &buildSystem
	}
	return nil, nil
}

// matchesAny reports whether any filename satisfies the marker.
func matchesAny(names []string, m marker) bool {
	for _, name := range names {
		switch {
		case m.name != "" && strings.EqualFold(name, m.name):
			return true
		case m.ext != "" && strings.EqualFold(filepath.Ext(name), m.ext):
			return true
		}
	}
	return false
}
