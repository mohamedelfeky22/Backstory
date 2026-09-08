# Feature Specification: The Analysis View

**Feature Branch**: `main` (no branch hook configured)

**Created**: 2026-09-08

**Status**: Draft

**Input**: User description: "Week 3 from Build Spec Section 13: UI screens 1 and 2, with paste-to-analysis working end to end. The demonstrable outcome is the core demo of Section 3.3 — a developer pastes a stack trace and, without configuring anything, sees their own source with the failing line highlighted and a note that they changed that file minutes ago and have not committed it."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Paste an error and see my own code (Priority: P1)

A developer has a stack trace in their clipboard. They open Backstory, paste, and without pressing
anything watch the input area give way to an analysis: the error type and message at the top, a
ranked list of suspects each carrying the reasons it is ranked there, their own source with the
failing line highlighted, and — when it applies — a plain statement that they changed that line
minutes ago and have not committed it, with the diff beneath it.

**Why this priority**: Build Spec Section 3.3 names this exact moment as the product demo, and
Section 13 makes Week 3 the checkpoint on it. Two weeks of deterministic analysis exist to make
this land. Everything else in this feature is either the way in to this screen or a way to check
what it says.

**Independent Test**: Open the application with a project selected, paste a real stack trace from
that project with an uncommitted edit to the failing line, and confirm the analysis replaces the
input area without any further action, showing the highlighted failing line and the uncommitted
diff.

**Acceptance Scenarios**:

1. **Given** a project with a real Git history, **When** the developer pastes a stack trace from
   that project, **Then** an analysis appears without the developer pressing a button.
2. **Given** the pasted trace names a file that exists in the project, **When** the analysis
   appears, **Then** it shows that file's source with the failing line visibly distinguished from
   the lines around it.
3. **Given** the implicated file has uncommitted changes covering the failing line, **When** the
   analysis appears, **Then** that file is the top suspect and its uncommitted diff is shown more
   prominently than the surrounding evidence.
4. **Given** a suspect is displayed, **When** the developer reads it, **Then** every signal that
   contributed to its rank is shown as a distinct labelled item.
5. **Given** the top suspect, **When** the analysis first appears, **Then** it is already expanded,
   and the developer scrolls rather than clicking to see its evidence.
6. **Given** the trace resolves several frames, **When** the analysis appears, **Then** it is one
   scrollable page with no tabs.
7. **Given** the analysis is on screen, **When** the developer looks for the primary action,
   **Then** it is reachable without scrolling, wherever they are on the page.

---

### User Story 2 - Choose the project this error came from (Priority: P2)

A developer opening Backstory for the first time is asked for one thing: which folder their project
is in. They pick it, see a one-line confirmation of what was detected, and land in the paste area.
Afterwards the project is remembered, shown in the header, and switching to another is one click.

**Why this priority**: US1 cannot run without a project, but the demo is the reason the product
exists, so this serves it rather than leading it. It is also the whole of AC-1: from a cold start,
a developer reaches a usable paste area without an account and without hand-writing configuration.

**Independent Test**: Start with no remembered project, choose a folder, and confirm the detected
language and build system are stated and the paste area is focused — timed, from launch, against
the 45-second budget.

**Acceptance Scenarios**:

1. **Given** no project has ever been chosen, **When** the application opens, **Then** the only
   thing asked for is a project folder.
2. **Given** a folder has been chosen, **When** detection completes, **Then** a single line states
   what was detected, including whether it is a Git working tree.
3. **Given** detection has completed, **When** the developer looks at the screen, **Then** the paste
   area is present and focused, ready for a paste with no further clicks.
4. **Given** a project has been used before, **When** the application opens again, **Then** it opens
   on that project with no folder prompt.
5. **Given** more than one project has been used, **When** the developer opens the project selector,
   **Then** switching to another is a single click.
6. **Given** a folder is chosen that cannot be used as a project root, **When** detection runs,
   **Then** the reason is stated on the same screen and another folder can be chosen.

---

### User Story 3 - Check what was parsed against what I gave you (Priority: P3)

A developer who does not recognise the analysis wants to see the text they actually pasted, which
frames were understood, and which were not and why — without leaving the page.

**Why this priority**: Principle VII. An analysis a developer cannot check is one they must simply
trust, and the product's argument is that it never asks for that. It is also the honest answer when
the analysis is wrong: the developer finds out here rather than by acting on it.

**Independent Test**: Paste a trace mixing user frames, framework frames and an unresolvable frame,
and confirm the raw text is retrievable, framework frames are collapsed but reachable, and each
unresolved frame states its reason.

**Acceptance Scenarios**:

1. **Given** any analysis, **When** the developer looks for their original text, **Then** it is
   available on the same page, collapsed by default, and matches what they pasted.
2. **Given** frames the analysis could not resolve, **When** the developer expands them, **Then**
   each states why it did not resolve.
3. **Given** the trace contains framework frames, **When** the analysis appears, **Then** they are
   collapsed behind a disclosure and the developer's own frames are visible without interaction.
4. **Given** a bound was reached — input truncated, source withheld, evidence capped — **When** the
   analysis appears, **Then** it says so where the missing content would have been.
5. **Given** Git evidence could not be gathered, **When** the developer reads the analysis, **Then**
   it states why rather than showing an empty section.

---

### User Story 4 - See that nothing left my machine, and what was withheld (Priority: P4)

A developer pasting a production stack trace onto a screen wants to know, without asking, that it
stayed on their machine — and to see where a secret was masked rather than wondering what the gap
in the text used to be.

**Why this priority**: The product asks for a crash from a machine holding real work. Principle III
makes the boundary absolute and Principle VIII makes redaction non-optional; this story is those two
promises made visible. It ranks below the analysis itself only because an invisible guarantee is
still a kept guarantee.

**Independent Test**: Paste text containing a connection string and a token, and confirm both render
as visible masked markers, the count is reported, and the privacy indicator states that nothing has
been sent.

**Acceptance Scenarios**:

1. **Given** the application is open, **When** the developer looks anywhere in the interface,
   **Then** an indicator states that everything is local and nothing has been sent.
2. **Given** pasted text contains a secret, **When** the analysis renders it, **Then** the secret is
   replaced by a visible marker naming what kind of value was withheld.
3. **Given** any analysis, **When** the developer looks for the redaction count, **Then** it is
   stated, including when it is zero.
4. **Given** displayed source contains a secret, **When** the source window renders, **Then** it is
   masked there too.

---

### User Story 5 - Come back to an error I saw earlier (Priority: P5)

A developer returning to Backstory sees the handful of cases they most recently looked at, each with
its error type, when it happened and whether it was solved, and can reopen one.

**Why this priority**: Section 7.2 puts it on the input screen, and it is what makes the store built
in Week 2 visible to a person for the first time. It is last because a developer who never uses it
still has the whole product.

**Independent Test**: Analyse two different errors, return to the input screen, and confirm both are
listed with their type, age and status, and that opening one shows its analysis again.

**Acceptance Scenarios**:

1. **Given** at least one case has been analysed for this project, **When** the input screen is
   shown, **Then** a short list of recent cases appears beneath the paste area.
2. **Given** a listed case, **When** the developer reads its entry, **Then** it shows the error type,
   when it happened, and whether it was solved.
3. **Given** a listed case, **When** the developer selects it, **Then** its analysis is shown.
4. **Given** no case has been analysed for this project, **When** the input screen is shown, **Then**
   the list is absent rather than replaced by an empty-state card.

---

### Edge Cases

- **Pasted text carrying markup.** Captured output is data, never instruction — and now, never
  markup either. A trace containing `<script>`, an event-handler attribute, or a styled element must
  appear as the characters the developer pasted. The same applies to text arriving from source
  files, commit messages, author names, branch names and file paths.
- **Pasted text carrying terminal control sequences.** Test-runner output is full of ANSI colour
  codes and carriage returns. They must not reach the screen as mojibake or as an attempt at
  formatting.
- **A paste that is not an error at all.** Prose, a configuration file, an empty clipboard. The
  result must be a page that says what was and was not found, not a blank screen.
- **A paste far larger than a stack trace.** A container log of tens of thousands of lines. The
  existing input cap applies and the interface must say it applied.
- **A source line thousands of characters long.** A minified bundle or a generated file must scroll
  rather than break the page.
- **A second paste while an analysis is still running.** The newer paste is the one the developer
  cares about.
- **A dragged file that is not text**, or is very large.
- **A project that is not a Git working tree**, or where Git is not installed.
- **A file that resolved but could not be read**, or was too large for a source window.
- **A frame that resolved ambiguously** between two candidate files, which the analysis refuses to
  guess between.
- **Non-Latin text** in a commit message, author name or source file.
- **A narrow window.** The analysis is one column of evidence; it must stay readable when the
  application sits beside an editor rather than filling a screen.
- **Another program on the machine reaching the local interface.** A page open in the developer's
  browser, or another process, must not be able to drive an interface that reads arbitrary files
  from disk.

## Requirements *(mandatory)*

Requirement identifiers are per-feature. FR-0xx below belong to this feature and are distinct from
the identically numbered requirements in `specs/001-stack-trace-resolution/spec.md` and
`specs/002-git-ranking-brief/spec.md`.

### Functional Requirements

**Getting in**

- **FR-001**: System MUST let a developer choose a project folder from within the interface, without
  editing a configuration file by hand and without creating an account.
- **FR-002**: System MUST state, in one line, what was detected for the chosen folder — including
  the language, the build system where one is found, and whether it is a Git working tree.
- **FR-003**: System MUST remember the chosen project and reopen on it.
- **FR-004**: System MUST allow switching between previously used projects in a single action.
- **FR-005**: System MUST state why a chosen folder cannot be used, and allow another to be chosen
  without restarting.

**Taking the error**

- **FR-006**: System MUST present a paste area that is focused when the application opens, so a
  paste is the first thing that can happen.
- **FR-007**: System MUST begin the analysis on paste, with no submit button.
- **FR-008**: System MUST accept a text file dragged onto the paste area as an alternative to a
  paste.
- **FR-009**: System MUST replace the input area with the analysis when it completes, and MUST show
  that work is in progress until then.
- **FR-010**: System MUST treat a new paste as superseding an analysis still in progress.

**The analysis**

- **FR-011**: System MUST present the analysis as a single scrollable page, never as tabs.
- **FR-012**: System MUST show the error type and message at the top, rendered larger than the
  evidence beneath it.
- **FR-013**: System MUST list suspects in rank order, each showing every signal that contributed to
  its rank as a distinct labelled item.
- **FR-014**: System MUST expand the top suspect by default.
- **FR-015**: System MUST render the source window for a resolved user-code frame with the failing
  line visually distinguished from the surrounding lines.
- **FR-016**: System MUST syntax-colour displayed source, and MUST render it read-only.
- **FR-017**: System MUST keep the developer's own frames visible without interaction, and MUST
  collapse framework frames behind a disclosure that can be opened.
- **FR-018**: System MUST show, for each implicated file, the attribution of the failing line, the
  recent commits touching the file, and the uncommitted changes.
- **FR-019**: System MUST render the uncommitted diff more prominently than the other Git evidence
  when it exists.
- **FR-020**: System MUST make the original captured text available on the same page, collapsed by
  default.
- **FR-021**: System MUST state, where the content would have been, every reason evidence is absent:
  a frame that did not resolve, a source window withheld, a cap that fired, Git evidence that could
  not be gathered.
- **FR-022**: System MUST keep a primary action reachable from anywhere on the page without
  scrolling.

**Recent cases**

- **FR-023**: System MUST list the most recently analysed cases for the current project on the input
  screen, each showing its error type, when it happened, and whether it was solved.
- **FR-024**: System MUST show a listed case's analysis when it is selected.
- **FR-025**: System MUST omit the list entirely when the project has no cases, rather than
  substituting an empty-state placeholder.

**Safety and privacy**

- **FR-026**: System MUST render all captured text — pasted output, source, diffs, commit messages,
  author names, file paths — as text, never as markup or as anything the interface will act upon.
- **FR-027**: System MUST strip terminal control sequences from captured text before displaying it.
- **FR-028**: System MUST display an indicator, visible at all times, stating that everything is
  local and nothing has been sent.
- **FR-029**: System MUST render every redacted value as a visible marker naming the kind of value
  withheld, and MUST NOT remove it silently.
- **FR-030**: System MUST report the number of values redacted, including when that number is zero.
- **FR-031**: System MUST NOT make a network request, and MUST load no resource from any origin
  other than itself.
- **FR-032**: System MUST accept interface requests only from the local machine, and MUST reject a
  request that did not originate from its own interface.
- **FR-033**: System MUST NOT expose an operation that reads or writes a path outside the chosen
  project and its own state.

**Cross-cutting**

- **FR-034**: System MUST use a dark theme by default.
- **FR-035**: System MUST NOT use a modal dialog anywhere in the main flow.
- **FR-036**: System MUST support returning from the analysis to the input screen from the keyboard.
- **FR-037**: System MUST remain fully usable with no agent configured.
- **FR-038**: System MUST NOT run when the developer is not using it — closing the application ends
  every process it started.

### Key Entities

- **Project**: A folder on this machine that errors are resolved against, carrying what was detected
  about it and when it was last used.
- **Case**: One captured error and everything found about it — the unit a developer returns to.
- **Analysis**: The result already defined by features 001 and 002: frames, source windows, Git
  evidence, ranked suspects, notices and the redaction report. This feature displays it and does not
  extend it.
- **Session**: One run of the application, from launch to close. Nothing outlives it except the
  project list, the case store and briefs already written.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: From launch with no project ever chosen, a developer reaches a focused paste area in
  under 45 seconds, without an account and without hand-writing configuration.
- **SC-002**: A pasted stack trace produces a completed analysis on screen in under 2 seconds on a
  mid-size repository.
- **SC-003**: At least one frame resolves to a file in the project and its source is displayed with
  the failing line visually distinguished.
- **SC-004**: An implicated file with uncommitted changes is ranked first and its uncommitted diff is
  displayed.
- **SC-005**: Every displayed suspect shows the signals that produced its rank, and those signals
  account fully for its score.
- **SC-006**: Output from a language other than the reference language still resolves a `path:line`
  reference found in the text and displays that source.
- **SC-007**: A connection string, a bearer token and an API key present in pasted text are masked in
  the interface and counted in the redaction report.
- **SC-008**: Captured text containing markup or a control sequence is displayed as the characters
  that were pasted, and nothing in it is acted upon.
- **SC-009**: A request to the local interface that did not originate from that interface is
  refused.
- **SC-010**: A full session makes no network request, verifiable by packet capture.
- **SC-011**: Cold start to an interactive paste area is under 2 seconds.
- **SC-012**: Idle memory stays below 200 MB.
- **SC-013**: The analysis is one scrollable page, and no modal dialog appears anywhere in the main
  flow.
- **SC-014**: The text a developer pasted is retrievable from the analysis page and matches what they
  pasted, character for character, after redaction.
- **SC-015**: Every absence in the analysis — an unresolved frame, a withheld source window, a cap
  that fired, missing Git evidence — carries a stated reason on screen.
- **SC-016**: Closing the application leaves no process running.

### The Week 3 checkpoint

Build Spec Section 13 makes this week a gate rather than a milestone, and the gate is a judgement
that no automated criterion above can make:

> **Is the analysis view genuinely useful before any agent is connected?**

It is answered by a developer using it on their own real failures for a working day, not by a test.
Passing means the screen is worth opening when no agent will be involved at all. Failing means the
analysis is the thing to fix, and Week 4 waits.

## Assumptions

- **Week 3 boundary.** Screen 3 does not exist this week, and no agent is configured or launched.
  Live agent execution, the solution view, case marking from the interface, and the CLI wrapper are
  Week 4.
- **The primary action is Copy brief (load-bearing).** Section 7.3 pins a `Fix with <agent>` button
  to the viewport, and there is no agent until Week 4. Section 6.5 already answers this: with no
  agent configured, the primary action becomes Copy brief and the product stays fully usable. So the
  pinned action this week copies the Week 2 brief to the clipboard. This is deliberately not a dead
  or disabled button — a developer can hand the brief to any assistant themselves, which makes the
  product complete on its own terms before Week 4 begins. If the intent was an inert placeholder,
  this is the assumption to overturn.
- **Choosing a folder is served by the application, not by the browser (load-bearing).** A browser
  cannot hand a page an absolute filesystem path, so a plain file input cannot satisfy FR-001. The
  application itself offers the folder chooser, since it is the part with filesystem access. The
  consequence is a directory-listing capability, which is exactly why FR-033 bounds what may be read
  and FR-032 bounds who may ask. If a native folder dialog is wanted instead, that changes this.
- **Analysis is re-run rather than replayed for a recent case.** Selecting a case from the recent
  list re-analyses its stored raw input against the project as it is now. This is the honest answer:
  the code has moved on since, and showing week-old evidence as current would be a claim the product
  cannot support. It also keeps this feature free of a second rendering path.
- **The shell is settled and is not re-decided here.** The constitution fixes it: one binary serving
  a local interface, no Tauri, no second language. This specification describes what a developer
  sees and does; how the interface is built and served is the plan's business.
- **"No network request" and "a local interface" are compatible, and the constitution says so.**
  Principle III forbids Backstory *making* a request; the Technology constraints separately mandate a
  local server. Listening on the loopback interface is neither an outbound request nor a server
  component in the sense Principle III rules out. What this does require is a narrowing of the
  Week 1 network ban for exactly one project, in the manner Week 2 narrowed the process ban — an
  implementation matter recorded here because the guarantee is a user-facing one.
- **Performance budgets are inherited, not renegotiated.** The 2-second analysis budget is already
  met headlessly; this feature must not spend it. Cold start and idle memory are new to this week
  because there was nothing to keep resident before.
