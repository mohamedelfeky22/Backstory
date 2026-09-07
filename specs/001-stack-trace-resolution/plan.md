# Implementation Plan: Headless Stack Trace Resolution

**Branch**: `001-stack-trace-resolution` (feature directory; git branch is currently `main`) | **Date**: 2026-09-07 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/001-stack-trace-resolution/spec.md`

## Summary

Turn captured error output plus a project root into the exact source lines that failed. A single
headless command reads text from stdin or a file, strips terminal damage from it, classifies it,
parses reference-language exception output into ordered frames, resolves each frame to an absolute
path inside the project, labels frames as user code or not, reads a source window around each
user-code frame, masks any secrets, and prints the result — human-readable by default, machine-
readable on demand so a corpus of real traces can be asserted automatically.

The technical core is a **path index built once per run** and queried by longest trailing-segment
match. That single structure answers both "does this frame live in my project" and "how do I map a
build-machine path onto this checkout", and it is what keeps the whole run inside the 2-second
budget. Everything else is deterministic text handling over the standard library.

## Technical Context

**Language/Version**: Go 1.22+ (pin the exact toolchain in `go.mod` at implementation time)

**Primary Dependencies**: None. Standard library only — `regexp`, `bufio`, `os`, `path/filepath`,
`unicode/utf8`, `encoding/json`, `testing`. Taking zero dependencies here matches the constitution's
posture of shelling out to `git` rather than adopting a library for it.

**Storage**: N/A for this feature. Nothing is persisted; results are printed and discarded. The
SQLite case store arrives in Week 2.

**Testing**: `go test` with table-driven cases and golden files. A corpus of real traces under
`testdata/corpus/`, each paired with the file and line a human confirmed correct, drives SC-003.

**Target Platform**: Windows, macOS, Linux. Primary development machine is Windows 11, which makes
case-insensitive path handling a first-class concern rather than an afterthought.

**Project Type**: CLI. This is the headless core of the eventual desktop application, not a
throwaway harness — the constitution requires the app and the CLI to ship as one binary sharing one
core, so these packages are the real ones.

**Performance Goals**: Full analysis under 2 seconds on a mid-size repository (SC-002). The path
index build dominates; parsing and window reading are negligible beside it.

**Constraints**: No network access of any kind. No writes to the target project. Deterministic
output for identical input. Bounded memory on adversarially large input.

**Scale/Scope**: Repositories up to roughly 50k files. Captured input capped at 10 MB with
per-line caps applied above that.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Evaluated against constitution v2.1.0, all nine principles.

| # | Principle | Gate | How this feature satisfies it |
|---|---|---|---|
| I | Deterministic Analysis | **PASS** | No model, no inference, no scoring. FR-026 requires byte-identical output for identical input; SC-007 tests it. |
| II | The Five-Step Workflow | **PASS** | This is step 2 (UNDERSTAND) plus the thinnest slice of step 3 (SHOW). No fix is written, no agent invoked. |
| III | Local Desktop Application | **PASS** | FR-024 forbids network requests; SC-005 verifies by packet capture. No server, no account, no telemetry. |
| IV | No Background Daemons | **PASS** | One command, one lifetime, exits. Nothing is left running. |
| V | Subprocess Agent Integration | **N/A** | No agent exists in Week 1. Deferred to Week 4. |
| VI | Read-Only Machine Access | **PASS** | FR-023 forbids writes; SC-006 verifies by checksum. FR-025 forbids running project commands. This feature does not even shell out to `git` — it only detects the presence of a working tree. |
| VII | Explainable and Falsifiable Output | **PASS** | FR-013 requires an explicit reason for every unresolved frame. FR-008 retains raw frame text so parsing can be checked against input. Masked values are shown as visible markers, never dropped. |
| VIII | Untrusted Content Boundary | **PASS** | FR-009 strips ANSI and control characters; FR-022 masks secrets before display, with no bypass offered. FR-027 mandates the per-line and per-field caps the principle requires. No brief is generated here, so the delimiter and preamble rules do not yet apply. |
| IX | Strict V1 Scope Discipline | **PASS** | FR-018 forbids an adapter interface. The design honours this literally: `classify()` returns a kind and a plain `switch` calls a concrete function. There is no `Parser` interface, no registry, no plugin table. The reference-language parser and the generic fallback are two independent packages that share no contract. |

**Result: gate passes.** No violation requires justification, so the Complexity Tracking table
below stays empty.

The one item worth a reviewer's attention is the Principle VIII gap. It is a genuine hole in the
specification rather than a design compromise: the spec lists "very large input must be bounded" as
an edge case but never turns it into a requirement, while the constitution states the cap
obligation outright. Design closes it, and the spec should gain a matching functional requirement.

## Project Structure

### Documentation (this feature)

```text
specs/001-stack-trace-resolution/
├── plan.md              # This file
├── research.md          # Phase 0 output
├── data-model.md        # Phase 1 output
├── quickstart.md        # Phase 1 output
├── contracts/           # Phase 1 output
│   ├── cli.md
│   └── analysis-output.schema.json
├── checklists/
│   └── requirements.md
├── spec.md
└── tasks.md             # Phase 2 output (/speckit-tasks — NOT created here)
```

### Source Code (repository root)

```text
cmd/
└── backstory/            # Single binary. The desktop app grows into this same
    └── main.go           # entrypoint later; `bst` is an install-time alias.

internal/
├── model/                # Shared domain types from data-model.md. No logic.
├── analyze/              # Pipeline orchestration: detect → capture → classify →
│                         # parse → resolve → read → redact. Pure composition.
├── project/              # Root validation, language and build-system detection,
│                         # Git working-tree presence. FR-001..FR-003.
├── capture/              # Parser tier, pure: size and line caps, ANSI and control
│                         # stripping, classification into exception/build/test/
│                         # generic. FR-004, FR-009, FR-027. Raw byte reading lives
│                         # in cmd/ so the caps stay inside the pipeline.
├── parse/
│   ├── dotnet/           # Reference-language parser: error type and message,
│   │                     # frames, inner-exception chains, compiler-generated
│   │                     # name demangling. FR-005..FR-008.
│   └── generic/          # path:line extraction for everything else. FR-017.
│                         # Shares no interface with dotnet/ — see Principle IX.
├── index/                # Project file index; longest trailing-segment lookup.
│                         # The mechanism behind FR-010 and FR-011.
├── resolve/              # Frame to absolute path, user vs framework labelling,
│                         # unresolved reasons. FR-010..FR-013.
├── source/               # Encoding-aware window reading, EOF clamping, failing
│                         # line marking. FR-014..FR-016.
├── redact/               # Secret pattern masking. FR-022.
└── render/               # Human-readable and machine-readable output, exit
                          # codes. FR-019..FR-021.

└── corpus/               # Test-only harness that loads corpus samples and runs
                          # them through the real pipeline. Drives SC-003.

testdata/
└── corpus/               # Real traces plus confirmed expectations.
```

**Structure Decision**: Standard Go layout — `cmd/` for the single binary, `internal/` for
everything else so nothing is importable from outside the module while the shape is still settling.
Packages are split by pipeline stage, mirroring the analysis stages in Build Spec Section 5, so the
Week 2 additions (git, rank, brief) drop in as sibling packages without rearranging what exists.

`parse/dotnet` and `parse/generic` are deliberately siblings with no shared type. If a second
reference language is ever added, that is when the contract gets designed — not now.

## Constitution Re-Check (post-design)

*Re-evaluated after Phase 1. Design artefacts: research.md, data-model.md, contracts/, quickstart.md.*

**Result: gate still passes.** No principle was weakened by the design, and two were strengthened:

- **Principle VIII gap closed.** R8 defines five caps — total input, line length, frame count,
  window count, source file size — each announced rather than silently applied. The gate condition
  flagged before Phase 0 is now satisfied by design.
- **Principle VII made structural, not aspirational.** The frame invariant in
  `contracts/analysis-output.schema.json` encodes it as a schema `oneOf`: `resolved_path` and
  `unresolved_reason` are mutually exclusive and jointly exhaustive. A frame cannot be dropped
  silently or resolved without an explanation, and a violation fails schema validation rather than
  waiting for someone to notice.
- **Principle I reinforced.** R3 refuses to break ambiguity ties. Guessing between candidate files
  would have been the easy path and would have produced confidently wrong answers — the exact
  failure this product exists to remove.

One design decision deserves a reviewer's scrutiny, recorded rather than buried:

1. **A test seam over the path index** (R9). Corpus tests substitute a path manifest for a real
   filesystem walk. This is a seam over *the filesystem*, not a `Parser` abstraction across
   languages, so Principle IX is intact — but it is the only interface in the design and should
   stay that way. Without it SC-003 cannot be automated at all.

### Amended after cross-artifact analysis

Four issues found by `/speckit-analyze` are resolved here:

- **`--no-redact` removed** (was CRITICAL). A flag disabling secret masking conflicts with Principle
  VIII, which admits no exception. The guard limiting it to non-terminal stdout was insufficient —
  piping to a file is still output. Corpus tests now assert on `RedactionReport` counts and marker
  positions, verifying the same behaviour without producing an unmasked byte.
- **`internal/capture` reclassified** from Delivery to the Parser tier. `analyze` (inner) legitimately
  calls it, which the previous layering forbade. `cmd/` now reads raw bytes; `capture` applies caps,
  strips ANSI and classifies as pure functions. This also keeps the Principle VIII caps inside the
  pipeline, where every entrypoint inherits them, rather than in a single entrypoint the desktop app
  could bypass.
- **`os/exec` banned outright** in Week 1, enforced by `depguard`, closing the verification gap on
  FR-025. Git presence is detected on disk, never by running `git`.
- **Input caps given a governing requirement** (FR-027), so the caps implemented in the pipeline are
  authorised by the specification rather than only by research.

## Complexity Tracking

> No Constitution Check violations, before or after design. Table intentionally empty.
