# Tasks: Headless Stack Trace Resolution

**Input**: Design documents from `/specs/001-stack-trace-resolution/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/](./contracts/)

**Tests**: **Included and mandatory.** Not a stylistic choice — the constitution requires that
"parsing and frame resolution MUST be tested against a corpus of real stack traces, not synthetic
examples", and SC-003 sets a numeric gate (30+ real traces, 95% accuracy) that cannot be met by
hand.

**Architecture and style**: Every task below is bound by the Architecture, Error handling, Go style
and File discipline sections of [`CLAUDE.md`](../../CLAUDE.md). The Dependency Rule is enforced
mechanically by T004, not left to reviewer memory. Note in particular that **no `Parser` interface
may be created** — dispatch is a plain `switch` on the captured output's kind (FR-018, Principle IX).

> ## ⚠️ Implementation language pivoted to C# / .NET (2026-09-07)
>
> Constitution v3.0.0 replaced Go with C# / .NET 10 + Native AOT. **The file paths in the
> tasks below name the superseded Go layout and are kept as written for traceability.** The
> work was completed against this mapping:
>
> | Task path (Go) | Actual location (C#) |
> |---|---|
> | `internal/model/` | `src/Backstory.Domain/` |
> | `internal/capture/` | `src/Backstory.Parsing/Capture/` |
> | `internal/parse/dotnet/` | `src/Backstory.Parsing/DotNet/` |
> | `internal/parse/generic/` | `src/Backstory.Parsing/Generic/` |
> | `internal/{index,resolve,source,project,redact}/` | `src/Backstory.Resolution/` |
> | `internal/analyze/` | `src/Backstory.Analysis/` |
> | `internal/render/`, `cmd/backstory/` | `src/Backstory.Cli/` |
> | `internal/corpus/`, all `*_test.go` | `tests/Backstory.Tests/` |
>
> Three tasks are satisfied by different mechanisms than their text describes, each of them
> stricter than the original:
>
> - **T004** — the Dependency Rule needs no linter. It is enforced by the compiler through the
>   `ProjectReference` graph: `Backstory.Domain` references nothing, so it *cannot* reach the
>   filesystem or the renderer. The API bans (`Process`, `HttpClient`, file writes, clocks) moved
>   to `BannedSymbols.txt` via `Microsoft.CodeAnalysis.BannedApiAnalyzers`, promoted to errors.
> - **T005** — the Go file-size script was removed with the Go tree. File discipline is currently
>   carried by review against CLAUDE.md rather than by a script; re-adding a `.cs` equivalent is
>   outstanding.
> - **T021/T072** — the corpus seam is `FileIndex.FromManifest`, a second factory rather than an
>   interface. The codebase has **zero interfaces of its own**, which satisfies Principle IX more
>   strictly than the plan required.

**Organization**: Tasks are grouped by user story so each can be implemented and tested
independently.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: Which user story this task belongs to (US1, US2, US3)
- Exact file paths are included in every task

## Path Conventions

Go project per [plan.md](./plan.md): `cmd/backstory/` for the single binary, `internal/` for
packages, `testdata/corpus/` for fixtures. Go tests live beside the code they exercise as
`*_test.go` — there is no separate `tests/` tree.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Project initialization and the guardrails that keep the architecture honest

- [X] T001 Initialize Go module in `go.mod` with module path `github.com/mohamedelfeky22/Backstory` and a pinned toolchain directive
- [X] T002 Create the package skeleton from plan.md in `cmd/backstory/` and `internal/{model,analyze,project,capture,parse/dotnet,parse/generic,index,resolve,source,redact,render,corpus}/`, each with a doc comment naming its layer and pipeline stage
- [X] T003 [P] Configure linting in `.golangci.yml` enabling `govet`, `staticcheck`, `errcheck`, `gofmt`, `revive`
- [X] T004 [P] Enforce the Dependency Rule and the command-execution prohibition mechanically with `depguard` rules in `.golangci.yml`: `internal/model` may import no other internal package; `internal/parse/**` and `internal/capture` may import neither `os` nor `path/filepath`; nothing inner may import `internal/render` or `cmd/`; and **`os/exec` is banned repository-wide**, which is what verifies FR-025
- [X] T005 [P] Add a file-size guard flagging any `.go` file over 500 lines in `scripts/check-file-size.sh`, wired into the lint target
- [X] T006 [P] Add build, test, corpus and lint targets in `Makefile`
- [X] T007 [P] Document the corpus sample layout (`trace.txt`, `project.txt`, `expected.json`) in `testdata/corpus/README.md`

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The shared pipeline every user story runs through

**⚠️ CRITICAL**: No user story work can begin until this phase is complete

> This phase is unusually heavy, and that is inherent rather than a planning smell: the feature is
> one linear pipeline and all three stories traverse most of it. US1 adds the reference-language
> parser, US2 the classification layer, US3 the fallback parser — everything else is shared.

### Domain layer — pure types, zero internal imports (data-model.md)

- [X] T008 [P] Define `Project` with root, git-tree flag, language and build system in `internal/model/project.go`
- [X] T009 [P] Define `CapturedOutput`, `Kind` and `CapNotice` in `internal/model/capture.go`
- [X] T010 [P] Define `Error` (recursive `Inner`, depth cap 16), `Frame` and the `UnresolvedReason` enum in `internal/model/frame.go`
- [X] T011 [P] Define `CodeWindow`, `RedactionReport` and `AnalysisResult` in `internal/model/result.go`

### Resolver layer — project detection (FR-001..FR-003)

- [X] T012 Validate the project root exists, is a directory and is readable, returning a wrapped error for `cmd/` to map to exit 2, in `internal/project/detect.go`
- [X] T013 Detect Git working-tree presence by locating `.git` **without executing any git command**, in `internal/project/detect.go`
- [X] T014 [P] Detect language and build system from root marker files, treating failure as non-fatal degradation, in `internal/project/language.go`

### Parser tier — capture and input hardening, all pure (FR-004, FR-009, FR-027)

> `cmd/` reads the bytes; `capture` never touches I/O. This keeps the Principle VIII caps inside the
> pipeline where every entrypoint inherits them, instead of in one entrypoint the desktop app could
> bypass.

- [X] T015 [P] Apply the 10 MB total and 4 KB per-line caps to an in-memory byte slice, emitting a `CapNotice` for each cap that fires, in `internal/capture/caps.go` — **no file or stdin access in this package**
- [X] T016 [P] Strip ANSI escape sequences and control characters while preserving the raw original, in `internal/capture/sanitize.go`
- [X] T017 Classify cleaned output as `exception`, `build`, `test` or `generic` in `internal/capture/classify.go` (depends on T015, T016)

### Resolver layer — path index (R3, R5 — the technical core)

- [X] T018 Walk the project once building a case-folded filename to relative-path map, skipping `.git`, `bin`, `obj`, `node_modules`, `packages`, `.vs`, `.idea`, `dist`, `.backstory`, in `internal/index/build.go`
- [X] T019 Implement longest trailing-segment lookup returning a unique match or an ambiguity signal, **never breaking ties**, in `internal/index/lookup.go` (depends on T018)
- [X] T020 Sort candidate paths before comparison so results never depend on filesystem or map iteration order, in `internal/index/lookup.go` (depends on T019)
- [X] T021 Add the one sanctioned interface — a manifest-backed index built from a newline-separated path list, declared by its consumer and sharing the exact production lookup code — in `internal/index/manifest.go` (depends on T019)

### Resolver and delivery — shared services

- [X] T022 [P] Implement the seven redaction patterns emitting visible typed markers (`[redacted: jwt]`) and a per-kind count, in `internal/redact/redact.go`
- [X] T023 [P] Read a source window with BOM detection, UTF-8 validation, byte-to-rune fallback, EOF clamping and a 5 MB file cap, in `internal/source/window.go`
- [X] T024 Encode `AnalysisResult` as JSON conforming to `contracts/analysis-output.schema.json`, with deterministic key and slice ordering, in `internal/render/json.go` (depends on T008-T011)
- [X] T025 Read raw captured bytes from stdin or `--input` and hand them to `capture`, in `cmd/backstory/input.go` — the only place input I/O happens
- [X] T026 Wire the CLI surface from `contracts/cli.md` — flags, stdin/stdout/stderr separation, exit codes 0/1/2 — as the **only** place `os.Exit` is called, in `cmd/backstory/main.go`

**Checkpoint**: The pipeline runs end to end with no parser attached. User stories can now begin.

---

## Phase 3: User Story 1 - See the exact source that failed (Priority: P1) 🎯 MVP

**Goal**: Given a reference-language trace and a project root, print the absolute path, line number
and source window of the failure inside the developer's own code.

**Independent Test**: Pipe a real .NET trace in with `--project` and confirm the printed file, line
and source match where the exception was actually thrown (quickstart scenarios 1 and 2).

### Tests for User Story 1 ⚠️

> Write these first and confirm they fail before implementing.

- [X] T027 [P] [US1] Build the corpus harness that loads a sample directory and runs it through the real pipeline via the manifest index, in `internal/corpus/harness.go`
- [ ] T028 [P] [US1] Seed at least 10 real .NET traces captured from the owner's existing C# repositories into `testdata/corpus/`, each with a human-confirmed `expected.json` — subsumed by T075; the corpus target is tracked there.
- [X] T029 [P] [US1] Add table-driven golden tests for the frame grammar including localized-keyword and no-location variants in `internal/parse/dotnet/parse_test.go`
- [X] T030 [P] [US1] Add demangling tests covering async state machines, cached lambdas, display-class lambdas and local functions in `internal/parse/dotnet/demangle_test.go`
- [X] T031 [P] [US1] Add resolution tests covering build-path remapping and the ambiguity refusal in `internal/resolve/resolve_test.go`
- [X] T032 [P] [US1] Validate emitted JSON against `contracts/analysis-output.schema.json` in `internal/render/json_test.go`

### Implementation for User Story 1

- [X] T033 [P] [US1] Parse the exception header and `--->` inner-exception chain, honouring the depth cap, in `internal/parse/dotnet/header.go`
- [X] T034 [US1] Parse frame lines anchored structurally on a source-extension path followed by `:line <digits>`, treating `at`/`in` as a pre-filter only, in `internal/parse/dotnet/frame.go`
- [X] T035 [US1] Preserve frame ordinal and verbatim raw text for every frame in `internal/parse/dotnet/frame.go` (depends on T034)
- [X] T036 [US1] Demangle `<M>d__N`, `<>c__DisplayClassN_M`, `<>c` and `<Caller>g__Local|N_M` to readable symbols, keeping `rawSymbol` alongside, in `internal/parse/dotnet/demangle.go`
- [X] T037 [US1] Resolve each frame's file reference through the path index to an absolute on-disk path, preserving disk casing, in `internal/resolve/resolve.go`
- [X] T038 [US1] Implement build-machine path remapping by longest trailing-segment match in `internal/resolve/remap.go` (depends on T037)
- [X] T039 [US1] Orchestrate the pipeline detect → capture → classify → parse → resolve → read → redact as pure composition with no business rules of its own, in `internal/analyze/analyze.go`
- [X] T040 [US1] Read a source window for each resolved frame and mark the failing line in `internal/analyze/analyze.go` (depends on T039)
- [X] T041 [US1] Render the human-readable error header, suspect list and source windows in `internal/render/text.go`
- [X] T042 [US1] Return exit 0 when at least one frame resolves and exit 1 when none do, in `cmd/backstory/main.go` (depends on T039)
- [X] T043 [US1] Verify quickstart scenarios 1 and 2 pass end to end against a real project

**Checkpoint**: The core demo works. A developer can paste a trace and see their own failing source.

---

## Phase 4: User Story 2 - Separate my code from framework noise (Priority: P2)

**Goal**: Label every frame as user code or not, account for every unresolved frame by reason, and
read windows only for frames that are the developer's own.

**Independent Test**: Run a trace mixing application and framework frames and confirm every frame is
labelled, the reason counts plus resolved count equal the total, and no window is read for framework
code (quickstart scenario 3).

### Tests for User Story 2 ⚠️

- [X] T044 [P] [US2] Assert the accounting invariant — resolved plus per-reason counts equal total frames — in `internal/render/text_test.go`
- [X] T045 [P] [US2] Assert the schema invariant that the wire fields `resolved_path` and `unresolved_reason` (Go: `ResolvedPath`, `UnresolvedReason`) are mutually exclusive and jointly exhaustive on every frame, in `internal/render/json_test.go`
- [X] T046 [P] [US2] Add corpus samples containing framework-only traces and ambiguous filenames to `testdata/corpus/`

### Implementation for User Story 2

- [X] T047 [US2] Derive `IsUserCode` solely from successful resolution, never assigning it independently, in `internal/resolve/classify.go`
- [X] T048 [US2] Assign the complete `UnresolvedReason` taxonomy to every unresolved frame in `internal/resolve/resolve.go`. Go constants are `PascalCase`; the **wire values stay `snake_case`** exactly as the schema defines them — `no_file_info`, `ambiguous`, `not_in_project`, `file_unreadable`
- [X] T049 [US2] Group framework frames by namespace prefix for display only, forbidden from overriding a successful resolution, in `internal/render/group.go`
- [X] T050 [US2] Skip source window reads for non-user-code frames in `internal/analyze/analyze.go`
- [X] T051 [US2] Render the unresolved accounting section with counts by reason in `internal/render/text.go`
- [X] T052 [US2] Verify quickstart scenario 3 and confirm the counts reconcile exactly

**Checkpoint**: Forty frames of noise collapse to the two that matter, with nothing silently dropped.

---

## Phase 5: User Story 3 - Get something useful from any other language (Priority: P3)

**Goal**: Extract and resolve `path:line` references from output that has no dedicated parser.

**Independent Test**: Feed the tool output from a non-.NET toolchain and confirm any file reference
it contains is located and its source shown (quickstart scenario 4).

### Tests for User Story 3 ⚠️

- [X] T053 [P] [US3] Add corpus samples of non-.NET output — linter, build and test failures — to `testdata/corpus/` — same work as T077; delivered together.
- [X] T054 [P] [US3] Test `path:line` extraction across Windows and POSIX path shapes in `internal/parse/generic/extract_test.go`
- [X] T055 [P] [US3] Assert exit 1 with a clear message when unrecognised output contains no file references, in `internal/parse/generic/extract_test.go`

### Implementation for User Story 3

- [X] T056 [US3] Extract `path:line` references from arbitrary text in `internal/parse/generic/extract.go`
- [X] T057 [US3] Dispatch on `Kind` with a plain switch calling the concrete parser — **no `Parser` interface, no registry, no plugin table** (FR-018, Principle IX) — in `internal/analyze/analyze.go`
- [X] T058 [US3] Verify quickstart scenario 4 and confirm no adapter abstraction was introduced

**Checkpoint**: All three stories independently functional.

---

## Phase 6: Polish & Cross-Cutting Concerns

**Purpose**: The measurable gates that decide whether Week 1 is actually done

- [ ] T059 Grow the corpus to at least 30 admissible real traces in `testdata/corpus/`, rejecting synthetic samples — subsumed by T075; the corpus target is tracked there.
- [X] T060 Assert 95% top-user-frame accuracy across the corpus in `internal/corpus/corpus_test.go` — **the SC-003 gate** (depends on T059)
- [X] T061 [P] Assert byte-identical output across two runs on an unchanged project (SC-007) in `internal/analyze/determinism_test.go`
- [X] T062 [P] Assert every project file is byte-identical before and after a run by checksum (SC-006) in `internal/analyze/readonly_test.go`
- [X] T063 Verify zero network activity under packet capture (SC-005) and record the method in `quickstart.md` — same work as T080; delivered together.
- [X] T064 Benchmark full analysis under 2 seconds on a mid-size repository (SC-002) in `internal/analyze/bench_test.go` — same work as T079; delivered together.
- [X] T065 [P] Assert redaction cannot be disabled — no flag, environment variable, or build tag bypasses masking, and no such switch exists in the flag set — in `cmd/backstory/main_test.go`
- [X] T066 [P] Assert credentials in a source window are masked and counted (SC-009) in `internal/redact/redact_test.go`
- [X] T067 Surface every fired `CapNotice` in both the text and JSON renderers so no cap applies silently, in `internal/render/text.go` and `internal/render/json.go`
- [X] T068 [P] Write usage and corpus-contribution documentation in `README.md`
- [X] T069 Amend `specs/001-stack-trace-resolution/spec.md` with a functional requirement for the input caps, closing the Principle VIII gap recorded in the plan's Constitution Check
- [ ] T070 Run the full `quickstart.md` validation, all ten scenarios plus the corpus gate — same work as T083; blocked by the corpus gate.

### Architecture conformance gates

- [X] T071 Verify the Dependency Rule holds: `depguard` reports no violations and `internal/model` imports no other internal package, via `make lint`
- [X] T072 Audit that the manifest index seam is the **only** interface in the codebase; any second interface must be justified against Principle IX or removed
- [X] T073 Verify no `.go` file exceeds 500 lines and no file is named `util.go`, `helpers.go`, `common.go` or `misc.go`, via `scripts/check-file-size.sh`

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No dependencies
- **Foundational (Phase 2)**: Depends on Setup — **blocks all user stories**
- **User Stories (Phase 3-5)**: All depend on Foundational
- **Polish (Phase 6)**: Depends on all three stories

### User Story Dependencies

- **US1 (P1)**: Depends only on Foundational. Independently testable and shippable as the MVP.
- **US2 (P2)**: Depends on Foundational; refines the resolution output US1 produces. Independently
  testable, but only meaningful once frames are being resolved.
- **US3 (P3)**: Depends on Foundational only. Genuinely independent of US1 and US2 — it uses the
  same index and renderer but a different parser, so it could be built first if priorities changed.

### Critical Path

```
T001-T002 → T018-T021 (path index) → T037-T038 (resolution) → T060 (SC-003 gate)
```

The path index is the technical core (R3, R5). Everything downstream of resolution depends on it,
and the SC-003 accuracy gate is the measurement that says whether it works.

### Within Each User Story

- Tests are written and confirmed failing before implementation
- Domain types before services, services before rendering
- Corpus samples before the assertions that consume them

### Parallel Opportunities

- T003-T007 in Setup
- T008-T011 (domain types, separate files)
- T014, T015, T016 (detection, intake, sanitising — independent packages)
- T022, T023 (redaction and source reading)
- All US1 test tasks T027-T032
- All US2 test tasks T044-T046
- All US3 test tasks T053-T055
- T061, T062, T065, T066, T068 in Polish
- **US1 and US3 can proceed simultaneously** on separate parser packages once Foundational is done

---

## Parallel Example: User Story 1

```bash
# Tests first, all independent files:
Task: "Corpus harness in internal/corpus/harness.go"
Task: "Seed 10 real traces in testdata/corpus/"
Task: "Frame grammar golden tests in internal/parse/dotnet/parse_test.go"
Task: "Demangling tests in internal/parse/dotnet/demangle_test.go"
Task: "Resolution tests in internal/resolve/resolve_test.go"
Task: "Schema conformance test in internal/render/json_test.go"

# Then implementation — T033 parallel with T037, different packages and layers:
Task: "Exception header parsing in internal/parse/dotnet/header.go"
Task: "Frame resolution in internal/resolve/resolve.go"
```

---

## Implementation Strategy

### MVP First (User Story 1 only)

1. Phase 1 Setup → 2. Phase 2 Foundational (blocks everything) → 3. Phase 3 US1
4. **STOP and VALIDATE**: quickstart scenarios 1, 2, 6, 7 must pass
5. This is the Week 1 demo — a trace goes in, the right source comes out

### Incremental Delivery

1. Setup + Foundational → pipeline runs with no parser
2. **+ US1 → MVP.** The core demo works
3. **+ US2 →** the answer stops being buried in framework noise
4. **+ US3 →** every other language gets partial support for very little work
5. **+ Polish →** the SC-003 gate decides whether Week 1 is genuinely done

### Parallel Team Strategy

Foundational is the bottleneck and benefits from being done by one person for coherence. After
T025, US1 and US3 split cleanly across two developers on separate parser packages; US2 is best done
by whoever built US1, since it refines the same output.

---

## Notes

- **The ambiguity refusal (T019) is the highest-stakes task here.** Breaking ties would be the easy
  path and would produce confidently wrong answers — sending the developer, and later the agent, to
  source that never ran. That failure is the reason this product exists.
- **Skipping `bin` and `obj` (T018) is correctness, not speed.** They hold copies and generated
  variants of source that manufacture false ambiguity ties.
- **Determinism is easy to lose in Go** (T020, T061). Map iteration order is randomised; every
  collection must be explicitly sorted before rendering.
- **T004 makes the architecture enforceable.** Without import linting the Dependency Rule survives
  only as long as everyone remembers it; with it, a violation fails the build.
- T069 amends the spec rather than the code — it closes a genuine gap found during planning.
- Synthetic corpus samples are inadmissible. Padding the corpus would make the SC-003 gate confirm
  only that the parser agrees with itself.
- Commit after each task or logical group. Stop at any checkpoint to validate a story on its own.

---

## Phase 7: Convergence

**Purpose**: Close the gap between the artefacts and the code as it currently stands.
Appended by `/speckit-converge` on 2026-09-07, assessed against constitution v3.0.0 and the
C#/.NET implementation.

- [X] T074 **CRITICAL** Emit a `FileSize` CapNotice when a source file exceeds the 5 MB cap, and distinguish "too large to show" from "could not be opened", in `src/Backstory.Resolution/SourceReader.cs` and `src/Backstory.Analysis/AnalysisPipeline.cs` per FR-027 and Constitution VII (contradicts). Four of five caps report themselves; this one truncates the analysis silently and mislabels the frame `file_unreadable`, which is exactly the silent behaviour Principle VII forbids
- [ ] T075 Add 24 further human-confirmed real .NET traces to `testdata/corpus/`, bringing the corpus to the 30 SC-003 requires, per SC-003 (missing). Synthetic samples remain inadmissible
- [X] T076 Verify the Native AOT publish end to end — binary produced, size and startup recorded, real-trace run, determinism and redaction through the AOT path — per plan: Native AOT and Constitution v3.0.0 Technology constraints (partial). Requires the MSVC C++ toolchain
- [X] T077 Add non-.NET corpus samples (linter, build and test output) to `testdata/corpus/` per SC-004 and T053 (missing). The generic fallback currently has unit tests but no corpus coverage — same work as T053; delivered together.
- [X] T078 Assert that no flag, environment variable or build tag disables redaction, in `tests/Backstory.Tests/` per Constitution VIII (missing). The guarantee currently rests on the absence of code rather than on a test that would fail if someone added a bypass
- [X] T079 Add a benchmark asserting full analysis under 2 seconds on a mid-size repository per SC-002 (missing). The path index walk dominates; measure it before optimising anything else — same work as T064; delivered together.
- [X] T080 Record the packet-capture verification method and result for a full session in `quickstart.md` per SC-005 (missing). Partly mitigated already: `BannedSymbols.txt` makes `HttpClient`, `Socket` and `Dns` unreachable at compile time — same work as T063; delivered together.
- [X] T081 Re-add a file-discipline guard for `.cs` files (500-line hard limit, banned catch-all filenames) in `scripts/` per CLAUDE.md File discipline (missing). The Go script was deleted with the Go tree and nothing replaced it
- [X] T082 Narrow `BackstorySkipBans` in `tests/Backstory.Tests/Backstory.Tests.csproj` so tests are exempt only from the file-write bans they actually need, not from the network and process bans as well (unrequested). Fixtures must create files; nothing in the test suite needs `HttpClient`
- [ ] T083 Run the full `quickstart.md` validation, all ten scenarios plus the corpus gate, per T070 (missing) — same work as T070; blocked by the corpus gate.

**Checkpoint**: T074 is a real defect in shipped behaviour and should land first. T075 and T076
are what decide whether Week 1 can be called done.
