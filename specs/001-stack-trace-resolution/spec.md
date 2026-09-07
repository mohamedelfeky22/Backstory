# Feature Specification: Headless Stack Trace Resolution

**Feature Branch**: `main` (no branch hook configured)

**Created**: 2026-09-07

**Status**: Draft

**Input**: User description: "Week 1 deliverable from Build Spec Section 13 — project detection, reference-language stack trace parsing, frame resolution, and code window reading. Headless, tested against a corpus of real stack traces. Outcome: a command that takes a stack trace and prints the correct file, line and source."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See the exact source that failed (Priority: P1)

A developer has a stack trace from a crash in their project. They hand the trace to Backstory
along with the project folder. Backstory tells them the absolute path and line number of the
failure inside their own code, and prints the surrounding source with the failing line marked.

**Why this priority**: This is the entire product thesis reduced to its smallest honest form. If
this does not work, nothing downstream matters — the brief has nothing to carry, the analysis
view has nothing to render, and the agent gets no more than it would have had on its own.
Everything in Weeks 2 through 4 is an elaboration of this one capability.

**Independent Test**: Pipe a real stack trace into the command with a project path and confirm
the printed file, line and source window match where the exception was actually thrown. Delivers
value on its own: a developer can already use it to skip the manual hunt through frames.

**Acceptance Scenarios**:

1. **Given** a captured exception from the reference language and a project root containing the
   implicated files, **When** the developer runs the command, **Then** at least one frame resolves
   to an absolute path inside that project and the source window around the failing line is
   printed with the failing line clearly marked.
2. **Given** a trace whose frames reference build-machine absolute paths from another machine,
   **When** the developer runs the command against their local checkout, **Then** the frames are
   remapped onto the local project root and resolve correctly.
3. **Given** a trace whose referenced line number now exceeds the length of the file, **When** the
   command runs, **Then** it reports the line as beyond end-of-file and prints the available
   source rather than failing.
4. **Given** the same input run twice against an unchanged project, **When** the outputs are
   compared, **Then** they are byte-identical.

---

### User Story 2 - Separate my code from framework noise (Priority: P2)

A stack trace is mostly frames the developer did not write. The developer needs the handful of
frames that belong to them surfaced, and the rest identified as framework or third-party so they
can be set aside.

**Why this priority**: Resolution without this classification still works but buries the answer.
It is what turns forty frames into two. It is also the input to suspect ranking in Week 2, which
scores "resolves to a file inside the project" as a high-weight signal.

**Independent Test**: Run a trace containing both application and framework frames and confirm
each frame is labelled, that only user-code frames get source windows read, and that the labelling
matches the developer's own judgement of which code is theirs.

**Acceptance Scenarios**:

1. **Given** a trace mixing application frames with framework and standard-library frames, **When**
   the command runs, **Then** every frame is labelled as user code or non-user code.
2. **Given** a frame labelled non-user code, **When** the command runs, **Then** no source window
   is read for it and it is not presented as a candidate location.
3. **Given** a trace containing only non-user frames, **When** the command runs, **Then** it says
   plainly that nothing resolved into the project rather than printing an empty result.

---

### User Story 3 - Get something useful from any other language (Priority: P3)

A developer pastes output from a language Backstory does not parse in full — a build error, a
linter result, a test failure from another ecosystem. Backstory still finds the file references in
the text and shows the source.

**Why this priority**: It multiplies the product's reach for very little work, and covers a
surprising share of real build and test output. It is deliberately last because it must never
become the excuse to build a language-adapter abstraction, which the constitution forbids in V1.

**Independent Test**: Feed the command output from a language with no dedicated parser and confirm
any `path:line` reference in the text is located and its source displayed.

**Acceptance Scenarios**:

1. **Given** unrecognised output containing one or more `path:line` references, **When** the
   command runs, **Then** each reference that maps to a real file in the project is resolved and
   its source window printed.
2. **Given** unrecognised output with no file references at all, **When** the command runs, **Then**
   it reports that nothing could be located and exits with a non-zero status.

---

### Edge Cases

- **Compiler-generated frames**: async and iterator state machines, lambda display classes, and
  local functions appear under synthesised names rather than the symbol the developer wrote. These
  must map back to a readable declaring symbol rather than being shown raw or discarded.
- **Missing debug symbols**: frames carry no file or line at all. These must be labelled as
  unresolvable for that reason, not silently dropped.
- **Ambiguous file names**: the same file name exists in several projects within one solution. The
  system must not guess; it reports the frame unresolved and says why.
- **Path shape mismatches**: build-machine roots, case differences on Windows, mixed separators,
  and symlinked paths must not defeat resolution.
- **File moved or deleted** since the crash: reported as unresolvable with the reason, not a
  crash.
- **Copy-paste damage**: ANSI colour codes, control characters, hard-wrapped lines, and leading
  timestamps or container prefixes must be tolerated.
- **Encoding**: source files that are not UTF-8, or carry a byte-order mark, must still render
  correct source windows.
- **Very large input**: a multi-megabyte paste must be bounded rather than consuming unbounded
  memory or time.
- **Secrets in range**: a source window or echoed input containing a credential must be masked
  before it reaches the terminal.
- **Empty or whitespace-only input**: reported clearly rather than treated as a parse failure.

## Requirements *(mandatory)*

### Functional Requirements

**Project detection**

- **FR-001**: System MUST accept a project root path and determine whether it is a Git working
  tree, recording the result for later stages.
- **FR-002**: System MUST detect the project's language and build system from the files present at
  the root, and report what it detected.
- **FR-003**: System MUST fail with a specific, actionable message when the supplied path does not
  exist, is not a directory, or cannot be read.

**Classification and parsing**

- **FR-004**: System MUST classify captured output as runtime exception, build error, test failure,
  or generic.
- **FR-005**: System MUST extract the error type and error message from reference-language
  exception output.
- **FR-006**: System MUST extract an ordered list of frames, capturing symbol, file path, and line
  number wherever the input provides them.
- **FR-007**: System MUST resolve compiler-generated frames — async and iterator state machines,
  lambda display classes, and local functions — back to a readable declaring symbol.
- **FR-008**: System MUST retain the original raw text of every frame alongside its parsed fields.
- **FR-009**: System MUST strip ANSI escape sequences and control characters from input before
  parsing.

**Frame resolution**

- **FR-010**: System MUST map each frame's file reference to an absolute path inside the project
  root whenever a corresponding file exists.
- **FR-011**: System MUST remap absolute paths recorded on a different machine onto the local
  project root.
- **FR-012**: System MUST label every frame as user code or non-user code.
- **FR-013**: System MUST leave a frame unresolved, and state the reason, whenever no unambiguous
  match exists. It MUST NOT guess between candidates.

**Source reading**

- **FR-014**: System MUST read a window of source lines around each resolved user-code frame, with
  the window size configurable.
- **FR-015**: System MUST clamp windows to the bounds of the file and report when a referenced line
  lies beyond end-of-file.
- **FR-016**: System MUST mark the failing line distinctly within each window.

**Generic fallback**

- **FR-017**: System MUST extract `path:line` references from output it cannot parse in full and
  resolve them against the project.
- **FR-018**: System MUST NOT introduce any adapter interface, plugin contract, or language
  registry to support this fallback.

**Output**

- **FR-019**: System MUST print, for each resolved frame, the absolute path, the line number, and
  the source window, in a form readable in a terminal.
- **FR-020**: System MUST offer a machine-readable output mode so results can be asserted against a
  corpus automatically.
- **FR-021**: System MUST exit with a non-zero status when no frame resolves into the project.

**Safety and determinism**

- **FR-022**: System MUST mask secrets in any source window or input it echoes, using the standard
  pattern set.
- **FR-023**: System MUST NOT write to, create, or delete any file in the target project.
- **FR-024**: System MUST NOT make any network request.
- **FR-025**: System MUST NOT execute the project's build, test, or other commands.
- **FR-026**: System MUST produce identical output for identical input against an unchanged
  project.
- **FR-027**: System MUST bound captured input by total size, per-line length, frame count, source
  window count, and source file size. Every cap that fires MUST be reported in the output; none may
  be applied silently.

### Key Entities

- **Project**: A developer's codebase, identified by an absolute root path. Carries the detected
  language, build system, and whether it is a Git working tree.
- **Captured Output**: One block of text handed to the system, retained in full. Carries its
  classification.
- **Error**: The type and message extracted from captured output.
- **Frame**: One entry in a stack trace. Carries its position in the trace, its original text, the
  declaring symbol, the file reference and line as given, the absolute resolved path once mapped,
  whether it is user code, and — if unresolved — the reason.
- **Code Window**: A span of source lines around a resolved frame, with the failing line marked and
  its bounds relative to the file recorded.
- **Corpus Sample**: A stored real-world trace paired with the file and line a human confirmed as
  correct, used to measure resolution accuracy.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Given a reference-language trace and its project, at least one frame resolves to an
  absolute path within that project and the correct source window is displayed.
- **SC-002**: A trace is fully analysed in under 2 seconds on a mid-size repository.
- **SC-003**: Across a corpus of at least 30 real traces, at least 95% have their top user-code
  frame resolved to the file and line a human confirmed as correct.
- **SC-004**: Output from a language with no dedicated parser still yields at least one resolved
  file reference whenever the text contains one.
- **SC-005**: A complete run makes zero network requests, verifiable by packet capture.
- **SC-006**: Every file in the target project is byte-identical before and after a run, verifiable
  by checksum.
- **SC-007**: Running identical input twice against an unchanged project produces byte-identical
  output.
- **SC-008**: A trace with no frames inside the project exits with a clear explanation and a
  non-zero status, never an empty result or a crash.
- **SC-009**: A credential present in a displayed source window or echoed input is masked in the
  output.

## Assumptions

- **Week 1 boundary.** This feature is headless. There is no interface, no stored case history, no
  brief, and no agent involvement — those are Weeks 2 through 4. Git presence is only *detected*
  here; blame, recent commits, and the working diff are Week 2.
- **Reference language.** The reference language is C#/.NET, fixed by the constitution. Every other
  language is served by the generic `path:line` fallback, with no adapter abstraction.
- **Invocation.** The captured output arrives on standard input or as a file argument. The project
  root is given explicitly, defaulting to the current working directory.
- **Output shape.** Human-readable terminal output is the default, with a machine-readable mode
  available for corpus assertions. This keeps SC-003 automatable.
- **Code window size.** Defaults to roughly ten lines either side of the failing line, configurable.
- **Build-path remapping.** Paths recorded on another machine are remapped by matching the longest
  common trailing path segment against files in the project. *This is the assumption most worth
  confirming* — it is the mechanism that decides whether traces from CI and from colleagues resolve
  at all.
- **Corpus source.** Real traces are drawn from the existing C#/.NET repositories on the project
  owner's account, supplemented by traces captured during development. Synthetic traces do not
  count toward SC-003.
- **Redaction pulled forward.** Build Spec Section 13 schedules redaction for Week 2, but
  constitutional Principle VIII requires masking before *any* display, and this feature displays
  source. FR-022 therefore brings the standard pattern set forward. The user-editable deny list
  remains in Week 2. There is deliberately **no way to disable redaction** — no flag, environment
  variable, or build tag — because the principle admits no exception.
- **Input caps are a security control, not a performance tweak.** FR-027 exists because Principle
  VIII requires per-line and per-field caps so no single crafted line can dominate the output. They
  live inside the analysis pipeline rather than at the entrypoint, so every future caller inherits
  them.
- **No persistence.** Nothing is written to a case store in this feature. Results are printed and
  discarded, consistent with FR-023.
