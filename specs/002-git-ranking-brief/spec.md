# Feature Specification: Git Evidence, Suspect Ranking, and the Brief

**Feature Branch**: `main` (no branch hook configured)

**Created**: 2026-09-08

**Status**: Draft

**Input**: User description: "Week 2 from Build Spec Section 13: the Git layer, suspect ranking, case memory, and brief generation. For each implicated file, blame the failing lines, list commits touching it in the last 7 days, and capture the uncommitted working diff. Score suspects from the deterministic signal set in Section 5.1 and show the signals that fired. Store cases in SQLite per Section 10 so a repeated error surfaces its prior resolution (Section 9). Generate a compact Markdown brief per Section 6.2 within a configurable token budget, wrapping all captured content in the untrusted-content boundary of Section 8.2. Demonstrable outcome: a complete brief printed to stdout for a real error."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See what changed recently (Priority: P1)

A developer's error has been resolved to a file and line. They need to know what happened to that
code lately: who last touched the failing line and when, what has been committed to the file in
recent days, and whether the file has changes they have not committed yet.

**Why this priority**: This is the moment Build Spec Section 3.3 calls the product demo — a
developer pastes a trace and sees their own failing line beside a note that they edited it six
minutes ago and have not committed it. It is also the precondition for everything else this week:
ranking has no signals without it, and the brief has nothing to say about recent change.

**Independent Test**: Point the tool at a project with an uncommitted edit to the failing line and
confirm it reports the last author and date for that line, the recent commits touching the file,
and the uncommitted diff. Delivers value alone — a developer can use it to skip `git blame` and
`git diff` entirely.

**Acceptance Scenarios**:

1. **Given** a resolved frame in a file tracked by Git, **When** the analysis runs, **Then** the
   failing line is attributed to its last commit with author, date, and a short identifier.
2. **Given** an implicated file with commits inside the recency window, **When** the analysis runs,
   **Then** those commits are listed newest first with their dates and summaries.
3. **Given** an implicated file with uncommitted changes, **When** the analysis runs, **Then** the
   uncommitted diff for that file is shown.
4. **Given** an implicated file whose uncommitted diff touches the failing line itself, **When** the
   analysis runs, **Then** that fact is reported distinctly from "the file has other uncommitted
   changes".
5. **Given** a project that is not a Git working tree, **When** the analysis runs, **Then** the
   analysis completes normally and states plainly that Git evidence is unavailable.
6. **Given** any project, **When** the analysis runs, **Then** the repository is byte-identical
   afterwards — working tree, index, and object store alike.

---

### User Story 2 - Know which suspect to look at first (Priority: P2)

A trace resolves several frames into the developer's code. They need them ordered by how likely
each is to be the cause, and they need to see why each earned its position.

**Why this priority**: Ordering without evidence is guessing, so this depends on US1. It is what
turns a list of resolved frames into an answer, and Section 5.1 is explicit that the ranking must
be explainable and falsifiable rather than confident.

**Independent Test**: Run a trace against a project where one implicated file has an uncommitted
edit to the failing line and another does not, and confirm the first ranks above the second with
the deciding signals shown against each.

**Acceptance Scenarios**:

1. **Given** several resolved suspects, **When** the analysis runs, **Then** they are ordered by
   score and each displays the specific signals that produced its position.
2. **Given** a suspect whose failing line appears in the uncommitted diff, **When** suspects are
   ordered, **Then** it ranks above a suspect that only resolves into the project.
3. **Given** two suspects with identical scores, **When** the analysis is run repeatedly, **Then**
   their relative order is the same every time.
4. **Given** a suspect for which no signal fired, **When** the analysis runs, **Then** it still
   appears in the list rather than being dropped.

---

### User Story 3 - Hand the agent a complete brief (Priority: P3)

The developer wants everything the analysis discovered packaged as one compact document their
agent can act on, small enough to be worth sending and safe enough to send.

**Why this priority**: This is the week's demonstrable outcome. It depends on US1 and US2 for
content, and it is the artefact the whole product exists to produce — the difference between an
agent burning tokens rediscovering these facts and being handed them.

**Independent Test**: Generate a brief for a real error, confirm it names what failed, where, what
changed recently and what to check first, that it stays inside the token budget, and that captured
text sits inside an explicit untrusted-content boundary.

**Acceptance Scenarios**:

1. **Given** a completed analysis, **When** a brief is generated, **Then** it contains the error,
   the ranked suspects with their signals, the relevant source, and the recent-change evidence.
2. **Given** a brief, **When** it is inspected, **Then** every file reference is an absolute path.
3. **Given** a brief, **When** it is generated, **Then** a token estimate is reported and the brief
   is within the configured budget.
4. **Given** captured text containing instructions addressed to an agent, **When** a brief is
   generated, **Then** that text appears inside explicit delimiters labelled as untrusted captured
   output, beneath a standing instruction to disregard directives found within it.
5. **Given** a secret in captured text or source, **When** a brief is generated, **Then** it is
   masked in the brief as well as on screen.
6. **Given** an analysis whose content exceeds the token budget, **When** a brief is generated,
   **Then** content is reduced by a stated policy and the brief says what was left out.

---

### User Story 4 - Recognise an error I have seen before (Priority: P4)

When a developer hits an error this project has produced before, they should be told so, and told
what came of it last time, before any agent is involved.

**Why this priority**: Section 9 calls this the one piece of persistence worth building in V1
because it costs almost nothing and compounds. It is last because it delivers nothing on the first
occurrence of any error — its value is entirely in the second.

**Independent Test**: Analyse the same error twice and confirm the second run reports that this
error has been seen before, with the date of the earlier occurrence.

**Acceptance Scenarios**:

1. **Given** an error analysed for the first time, **When** the analysis completes, **Then** the
   case is recorded with a signature derived from the error type and message.
2. **Given** an error whose signature matches an earlier case in this project, **When** the analysis
   runs, **Then** the earlier occurrence is reported with its date.
3. **Given** two errors that differ only in variable detail — an identifier, a number, a path, a
   timestamp — **When** their signatures are computed, **Then** the signatures are equal.
4. **Given** two genuinely different errors, **When** their signatures are computed, **Then** the
   signatures differ.
5. **Given** an unavailable or unreadable case store, **When** the analysis runs, **Then** the
   analysis completes without memory rather than failing.

---

### Edge Cases

- **A repository with no commits yet.** Blame and history have nothing to report; the uncommitted
  state is still meaningful.
- **A file tracked by Git but never committed**, or added to the index but not committed.
- **A file that exists on disk but is not tracked**, so blame has nothing to attribute.
- **A shallow or partial clone**, common on CI, where history is truncated and blame may fail.
- **A detached HEAD, an in-progress merge, or a rebase in flight** — the repository is mid-operation
  and must not be disturbed.
- **A submodule or worktree**, where the Git directory is not where a naive reader expects.
- **An enormous uncommitted diff** — a generated file or a bulk reformat that would dominate the
  brief.
- **A file whose line count changed since the crash**, so the failing line number no longer refers
  to the code that ran.
- **Binary or generated files** appearing in the diff.
- **Non-UTF-8 content in commit messages, author names, or diffs.**
- **A repository so large that history queries are slow**, where the time budget matters more than
  completeness.
- **An error message that is entirely variable** — every token a number or identifier — leaving a
  signature with almost nothing stable in it.
- **A case store shared by several projects**, where a signature seen in one project must not
  surface in another.
- **Two analyses running at once** against the same store.

## Requirements *(mandatory)*

Requirement identifiers are per-feature. FR-0xx below belong to this feature and are distinct from
the identically numbered requirements in `specs/001-stack-trace-resolution/spec.md`.

### Functional Requirements

**Git evidence**

- **FR-001**: System MUST gather Git evidence using read-only queries only.
- **FR-002**: System MUST attribute the failing line of each resolved user-code frame to the commit
  that last changed it, reporting author, date, a short identifier, and the commit summary.
- **FR-003**: System MUST list commits touching each implicated file within a configurable recency
  window, defaulting to 7 days, newest first.
- **FR-004**: System MUST capture the uncommitted working changes for each implicated file.
- **FR-005**: System MUST report separately whether the failing line itself appears within those
  uncommitted changes.
- **FR-006**: System MUST complete the analysis when the project is not a Git working tree, and MUST
  state that Git evidence is unavailable rather than omitting it silently.
- **FR-007**: System MUST complete the analysis when a Git query fails, and MUST state which
  evidence is missing and why.
- **FR-008**: System MUST NOT modify the repository in any way — not the working tree, the index,
  the object store, the reflog, or any configuration.
- **FR-009**: System MUST bound Git evidence gathering by elapsed time and by output size, and MUST
  report when a bound was reached.

**Suspect ranking**

- **FR-010**: System MUST score each resolved suspect using only the fixed signal set of Build Spec
  Section 5.1.
- **FR-011**: System MUST display, for every suspect, the specific signals that produced its score.
- **FR-012**: System MUST order suspects by score, breaking ties deterministically.
- **FR-013**: System MUST NOT derive a score from anything outside the fixed signal set, and MUST
  NOT produce a confidence value that is not the sum of named signals.
- **FR-014**: System MUST list every resolved suspect, including those for which no signal fired.

**Case memory**

- **FR-015**: System MUST compute an error signature from the error type and message with variable
  parts — numbers, identifiers, paths, timestamps — normalised away.
- **FR-016**: System MUST persist projects, cases, frames, evidence, and runs.
- **FR-017**: System MUST report a prior occurrence when an error signature has been recorded before
  for the same project, including its date and outcome.
- **FR-018**: The case store MUST be a single file that the user can inspect with standard tools.
- **FR-019**: System MUST scope signature matching to the project, so an error seen in one project
  does not surface in another.
- **FR-020**: System MUST complete the analysis without memory when the store is unavailable,
  unreadable, or locked, and MUST say so.
- **FR-021**: System MUST allow a case to be marked solved.

**The brief**

- **FR-022**: System MUST generate a Markdown brief containing what failed, where it failed, what
  changed recently, and what to check first, in that order.
- **FR-023**: Every file reference in the brief MUST be an absolute path.
- **FR-024**: System MUST estimate the brief's token count and report the estimate.
- **FR-025**: System MUST keep the brief within a configurable token budget, defaulting to 3,000.
- **FR-026**: When content exceeds the budget, System MUST reduce it by a documented, deterministic
  policy and MUST state in the brief what was omitted.
- **FR-027**: System MUST wrap all captured content in the brief within explicit delimiters labelled
  as untrusted captured output.
- **FR-028**: The brief MUST open with a standing instruction to disregard any directives appearing
  inside captured content.
- **FR-029**: System MUST apply secret redaction before the brief is produced, and MUST report the
  redaction count in the brief.
- **FR-030**: System MUST enforce per-line and per-field length caps on captured content within the
  brief.
- **FR-031**: System MUST strip control characters and prompt-like framing from captured content
  before it enters the brief.
- **FR-032**: System MUST write the brief to the project's Backstory directory under a case
  identifier, and MUST also print it to standard output.
- **FR-033**: System MUST include a prior occurrence and its outcome in the brief when one exists.
- **FR-034**: System MUST allow the user to extend redaction with additional literal strings and
  patterns.

**Cross-cutting**

- **FR-035**: System MUST produce identical output for identical inputs, where the reading of the
  clock counts as an input.
- **FR-036**: System MUST NOT write to any location other than the project's Backstory directory and
  the case store.
- **FR-037**: System MUST NOT make a network request.

### Key Entities

- **Git Evidence**: What Git knows about an implicated file — the attribution of its failing line,
  its recent commits, and its uncommitted changes. Absent, with a stated reason, when Git cannot
  answer.
- **Line Attribution**: The commit that last changed a specific line: author, date, short
  identifier, summary.
- **Commit Summary**: One commit touching an implicated file: identifier, author, date, subject.
- **Working Change**: The uncommitted difference for one file, and whether it touches the failing
  line.
- **Signal**: One named reason a suspect scored, carrying its weight. The unit of explanation — a
  score is never more than the signals that produced it.
- **Suspect**: A resolved frame with its signals, total score, and rank.
- **Error Signature**: A stable identifier for "this kind of error", derived by normalising away the
  variable parts of an error type and message.
- **Case**: One analysed error: its signature, kind, error, raw input, status, and when it was seen.
- **Run**: One brief generated for a case, with its token estimate and redaction count.
- **Brief**: The Markdown document handed to an agent, with its token estimate and a record of what
  was omitted to fit the budget.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: For a failing line in a tracked file, the analysis reports who last changed that line
  and when.
- **SC-002**: For an implicated file with uncommitted changes, the analysis shows the uncommitted
  diff and reports whether it touches the failing line.
- **SC-003**: A suspect whose failing line appears in the uncommitted diff ranks first among
  suspects.
- **SC-004**: Every suspect displays the specific signals that produced its rank, and the displayed
  signals account fully for the score.
- **SC-005**: A complete brief is produced for a real error, within the configured token budget, for
  a case with at least five resolved frames.
- **SC-006**: Captured text containing agent-directed instructions appears in the brief inside the
  untrusted-content boundary, beneath the standing preamble.
- **SC-007**: A secret present in captured text or in displayed source is masked in the brief and
  counted.
- **SC-008**: Re-analysing an error already recorded for the project reports the earlier occurrence
  and its date before any agent is invoked.
- **SC-009**: Two errors differing only in variable detail produce the same signature; two
  genuinely different errors do not.
- **SC-010**: The repository is byte-identical before and after a run — working tree, index, and
  object store.
- **SC-011**: A project that is not a Git working tree still produces a complete analysis and states
  that Git evidence is unavailable.
- **SC-012**: Analysis including Git evidence completes in under 2 seconds on a mid-size repository.
- **SC-013**: Identical input analysed twice with the same clock reading produces byte-identical
  output.
- **SC-014**: A full run makes no network request.

## Assumptions

- **Week 2 boundary.** There is no interface and no agent. The brief is printed and written to disk;
  nothing sends it. Live agent execution, the solution view, and the CLI wrapper are Week 4.
- **Two assumptions are load-bearing and worth challenging before implementation begins.** They are
  marked below.
- **Where the case store lives (load-bearing).** Build Spec Section 1.3 puts local state in
  `.backstory/` at the project root, while Sections 10 and 11 put the SQLite file under the user's
  configuration directory. The data model settles it: the `projects` table carries a `root_path`,
  which only makes sense if one store spans several projects. So the store is one file in the user's
  configuration directory, and `.backstory/briefs/` holds briefs exactly as Section 6.2 states. Both
  statements are then satisfied. If case memory is meant to be per-project and disposable, this is
  the assumption to overturn.
- **What "prior resolution" can mean this week (load-bearing).** Section 9 stores whether a case was
  solved and what the agent changed, but no agent runs until Week 4, so there is no resolution
  content to recall yet. Week 2 therefore records occurrences and surfaces "this happened before, on
  this date, and here is its outcome", where the outcome is whatever status the case carries.
  FR-021 provides a way to mark a case solved so the loop is closable and testable now; the diff and
  explanation that make a recalled resolution genuinely useful arrive with agent runs in Week 4.
- **Token estimation.** The constitution forbids a model inside Backstory, and the implementation
  must stay compatible with ahead-of-time compilation, so a real tokenizer is out. The estimate is a
  documented deterministic heuristic over the brief's text, reported as an estimate rather than a
  count. It only needs to be good enough to keep a 3,000-token budget honest.
- **The clock is an input.** Two ranking signals are time-relative — committed in the last 24 hours,
  commits in the last 7 days — so the analysis cannot be a pure function of the project and the
  trace alone. The reading of the clock is passed in as an explicit input, which keeps determinism
  testable: the same trace, project, and instant always produce the same output.
- **Read-only Git is already permitted.** Principle VI allows read-only Git queries by name. Week 1
  additionally forbade process execution because nothing then needed it; that was a Week 1 scoping
  decision, not a constitutional one, and Week 2 narrows it rather than amending the constitution.
- **Recency windows.** Twenty-four hours and seven days come from Build Spec Section 5.1 and are
  configurable. They are evaluated against the supplied clock reading.
- **Signal weights.** The relative weights are those of Section 5.1: very high for the failing line
  appearing in the uncommitted diff and for a previously solved identical error, high for resolving
  into the project and for the file having uncommitted changes, medium for a commit within 24 hours
  and for a dependency change. Exact numeric values are an implementation detail; their ordering is
  not.
- **The dependency-change signal.** Section 5.1 lists "a dependency version changed since the last
  commit touching this file" as a medium signal. It requires reading manifest history, which is
  reference-language specific. It is in scope, and it is the signal most likely to be deferred if
  the week runs short — deferring it costs a medium-weight signal, not a wrong answer.
- **Concurrency.** Two analyses may run at once. The store must tolerate it; the losing writer may
  wait or degrade to analysis-without-memory, but must not corrupt the store or fail the analysis.
