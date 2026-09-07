# Phase 1 Data Model: Headless Stack Trace Resolution

**Date**: 2026-09-07 | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Everything here is in-memory and lives for one command invocation. Nothing is persisted — the
SQLite case store is Week 2. Field names below are conceptual; the JSON wire names are fixed by
[`contracts/analysis-output.schema.json`](./contracts/analysis-output.schema.json).

## Entity relationships

```text
Project ──────────┐
                  │
CapturedOutput ───┼──► AnalysisResult ──► RedactionReport
      │           │           │
      ▼           │           ├──► Error ──► (inner) Error ──► …
    Caps          │           │
                  │           └──► Frame [ordered] ──► CodeWindow (user-code frames only)
                  │
              PathIndex (built from Project, consumed by Frame resolution)
```

---

## Project

The developer's codebase. Established before any parsing happens.

| Field | Type | Notes |
|---|---|---|
| `root` | absolute path | Validated to exist, be a directory, and be readable (FR-003) |
| `is_git_working_tree` | bool | Presence of a working tree only. No git command is executed (FR-001) |
| `detected_language` | enum | From marker files at or near the root (FR-002) |
| `build_system` | enum | Same detection pass (FR-002) |

**Validation**: a non-existent, non-directory, or unreadable `root` is a fatal error with exit
code `2`. Detection failure is **not** fatal — an undetected language degrades to the generic
parser, it does not stop the run.

---

## PathIndex

The structure that makes resolution fast and build-path remapping possible (R3, R5).

| Field | Type | Notes |
|---|---|---|
| `by_filename` | map: case-folded filename → list of project-relative paths | Built by one directory walk |
| `file_count` | int | Reported so a suspiciously small index is visible |
| `skipped_dirs` | list | `.git`, `bin`, `obj`, `node_modules`, `packages`, `.vs`, `.idea`, `dist`, `.backstory` |

**Validation**: built exactly once per run. Skipping `bin` and `obj` is correctness-critical, not
an optimisation — those directories hold copies and generated variants of source that would create
false ambiguity ties (R5).

---

## CapturedOutput

One block of text handed to the tool, retained in full so parsing can be checked against it
(FR-008).

| Field | Type | Notes |
|---|---|---|
| `raw` | string | Verbatim, before any cleaning |
| `cleaned` | string | ANSI escapes and control characters stripped (FR-009) |
| `kind` | enum | `exception` \| `build` \| `test` \| `generic` (FR-004) |
| `caps_applied` | list of CapNotice | Every cap that fired, never silent (R8) |

### CapNotice

| Field | Type | Notes |
|---|---|---|
| `cap` | enum | `total_input` \| `line_length` \| `frame_count` \| `window_count` \| `file_size` |
| `limit` | int | The threshold that fired |
| `detail` | string | Human-readable, e.g. "input truncated at 10 MB" |

**State transition**: `raw → cleaned → classified`. Classification never mutates text; it only
selects which parser runs.

---

## Error

The exception type and message. Chains via `inner` for `--->` sequences (R1).

| Field | Type | Notes |
|---|---|---|
| `type` | string | e.g. `System.NullReferenceException` |
| `message` | string | Redacted before display |
| `inner` | Error or null | Recursive; depth capped at 16 |

**Validation**: `build`, `test` and `generic` output may legitimately have no `Error` at all. Its
absence is not a failure.

---

## Frame

One entry in a stack trace. The centre of gravity of this feature.

| Field | Type | Notes |
|---|---|---|
| `ordinal` | int | Position in the trace, 0-based. Order is preserved (FR-006) |
| `raw` | string | Original line, retained verbatim (FR-008) |
| `symbol` | string | Demangled where compiler-generated (FR-007, R2) |
| `raw_symbol` | string | Pre-demangling, kept so demangling is checkable |
| `file_ref` | string or null | Path exactly as it appeared in the trace |
| `line` | int or null | As it appeared |
| `resolved_path` | absolute path or null | Result of index lookup (FR-010, FR-011) |
| `is_user_code` | bool | True iff `resolved_path` is non-null (FR-012, R4) |
| `unresolved_reason` | enum or null | Required whenever `resolved_path` is null (FR-013) |

### unresolved_reason

| Value | Meaning |
|---|---|
| `no_file_info` | Frame carried no path or line — typically missing debug symbols |
| `ambiguous` | Several project files tied at the longest suffix match. **Never guess** (R3) |
| `not_in_project` | Filename absent from the index — framework or third-party code |
| `file_unreadable` | Matched a path, but it could not be opened |

**Validation — the invariant that matters**: `resolved_path` and `unresolved_reason` are mutually
exclusive and jointly exhaustive. Exactly one is set on every frame. This is Principle VII made
structural: a frame can never be quietly dropped, and it can never be resolved without an
explanation available for why.

`is_user_code` is *derived*, never assigned independently. The namespace heuristic of R4 affects
display grouping only and must not write to this field.

---

## CodeWindow

Source around a resolved user-code frame. Only user-code frames get one (FR-014, per R4).

| Field | Type | Notes |
|---|---|---|
| `frame_ordinal` | int | The frame this belongs to |
| `path` | absolute path | On-disk casing preserved, not the case-folded form |
| `start_line` / `end_line` | int | Clamped to file bounds (FR-015) |
| `focus_line` | int | The failing line, marked distinctly (FR-016) |
| `lines` | list of (number, text) | Redacted before display |
| `beyond_eof` | bool | True when `focus_line` exceeds the file length (FR-015) |
| `encoding` | enum | `utf8` \| `utf8-bom` \| `utf16le` \| `utf16be` \| `fallback` (R6) |

**Validation**: `start_line ≤ focus_line ≤ end_line` unless `beyond_eof`, in which case `focus_line`
is reported as given and the window shows the file's tail. Default span is ±10 lines, configurable.

---

## RedactionReport

Proof of what was withheld (R7, Principle VII).

| Field | Type | Notes |
|---|---|---|
| `count` | int | Total masks applied |
| `by_kind` | map: kind → int | `connection_string`, `bearer_token`, `api_key`, `url_credentials`, `private_key`, `jwt`, `cloud_key` |

**Validation**: masked values are replaced by a visible typed marker such as `[redacted: jwt]`.
Silent removal is forbidden. A zero count is reported explicitly rather than omitted, so "nothing
was withheld" is an affirmative statement.

---

## AnalysisResult

The root object rendered to stdout and serialised by the JSON contract.

| Field | Type | Notes |
|---|---|---|
| `project` | Project | |
| `kind` | enum | Mirrors `CapturedOutput.kind` |
| `error` | Error or null | |
| `frames` | ordered list of Frame | |
| `windows` | list of CodeWindow | |
| `redaction` | RedactionReport | |
| `notices` | list of CapNotice | Caps that fired |
| `resolved_count` | int | Drives the exit code (FR-021) |

**State transition**: `detect → capture → classify → parse → resolve → read → redact → render`.
Each stage is a pure function of its input plus the immutable `Project` and `PathIndex`, which is
what delivers the determinism FR-026 requires and SC-007 tests.

---

## CorpusSample *(test-only)*

Not a runtime entity. Defined here because SC-003 depends on its shape (R9).

| Field | Type | Notes |
|---|---|---|
| `trace` | file | `trace.txt`, verbatim real-world capture |
| `project_manifest` | file | `project.txt`, newline-separated relative paths |
| `expected` | file | `expected.json`, human-confirmed per-frame truth |

**Validation**: synthetic traces do not count toward SC-003. A sample is admissible only if its
trace came from a real failure and a human confirmed the expected file and line.

---

## Forward compatibility

Build Spec Section 10 defines the Week 2 SQLite schema (`projects`, `cases`, `frames`, `evidence`,
`runs`). The entities here map onto it deliberately: `Project` → `projects`, `CapturedOutput` +
`Error` → `cases`, `Frame` → `frames`, and `CodeWindow` → an `evidence` row of kind `code_window`.

No persistence code is written in this feature. The alignment exists so Week 2 adds a storage layer
beneath an unchanged model rather than reshaping it — but nothing here depends on that schema, and
if Week 2 finds a better shape, nothing in this feature blocks the change.
