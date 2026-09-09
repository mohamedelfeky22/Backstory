# Tasks: The Agent Loop

**Input**: Design documents from `/specs/004-agent-loop/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/](./contracts/)

**Tests**: **Included and mandatory.** This week starts processes that edit the developer's source
code. Two properties cannot be reviewed into correctness — that a stopped run and everything it
started is gone within a second, and that a wrapped command that succeeds is invisible — and both
fail silently when they fail. A third, that Backstory itself writes nothing, is the constitutional
claim the week rests on.

**Architecture and style**: Every task is bound by [`CLAUDE.md`](../../CLAUDE.md). Four rules carry
more weight than usual:

- **No new interfaces.** `AgentProcess` is a concrete type. There is no `IAgent`, no runner
  registry, and no provider abstraction — the second agent kind does not exist, and Principle IX
  says the abstraction gets designed when it does.
- **Process execution stays confined.** After this week three projects may start a process:
  `Backstory.Git`, `Backstory.Agent`, `Backstory.Wrapper`. Nothing else, and the ban lists are what
  make that true rather than the review.
- **Backstory writes no source.** The file-write ban stays in every list except `Backstory.Memory`
  and `Backstory.Cli`. The solution's diff is *read*, never composed.
- **The clock is an input.** Both new projects keep the clock banned; run instants are read at the
  delivery edge and passed inward.

**Organization**: Grouped by user story so each is independently implementable and testable.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: US1 run and watch · US2 the solution · US3 stop · US4 configuring an agent · US5 case memory · US6 the CLI wrapper

## Path Conventions

Two new projects, `src/Backstory.Agent/` and `src/Backstory.Wrapper/`. Front end under
`src/Backstory.Ui/wwwroot/`, embedded. Tests in `tests/Backstory.Tests/`. Requirement identifiers
`FR-0xx` and `SC-0xx` refer to **this feature's** spec.

---

## Phase 1: Setup — two projects, two narrowed lists

**Purpose**: Create the only two places that may gain `Process`, and prove nothing else did.

- [X] T001 Create `src/Backstory.Agent/Backstory.Agent.csproj` referencing `Backstory.Domain` and nothing else, and add it to `Backstory.slnx`
- [X] T002 Create `src/Backstory.Wrapper/Backstory.Wrapper.csproj` referencing `Backstory.Domain` and nothing else, and add it to `Backstory.slnx`
- [X] T003 Reference `Backstory.Agent` and `Backstory.Git` from `src/Backstory.Ui`, and `Backstory.Wrapper` from `src/Backstory.Cli`; reference both new projects from `tests/Backstory.Tests`, keeping every arrow pointing inward
- [X] T004 [P] Create `BannedSymbols.Agent.txt` — a copy of `BannedSymbols.Git.txt` relaxing `System.Diagnostics.Process` only, still banning `HttpClient`, `Socket`, `TcpClient`, `WebClient`, `WebRequest`, `Dns`, `HttpListener`, every file write, the clock and reflection
- [X] T005 [P] Create `BannedSymbols.Wrapper.txt` on the same terms, for the same reason: two capabilities that must not be able to reach each other's job
- [X] T006 Select both in `Directory.Build.targets` under new `BackstoryAgentProject` / `BackstoryWrapperProject` properties, following the existing pattern (`.targets`, not `.props`, which cannot see the project's own properties)
- [X] T007 Extend `tests/Backstory.Tests/BanNarrowingTests.cs`: `Process` appears in exactly three lists and no more, `HttpListener` still in exactly one, and neither new list has quietly picked up file writes or `DateTimeOffset.UtcNow`
- [X] T008 [P] Verify Native AOT still publishes with both projects referenced, and record the binary size delta against the current 8.5 MB in `PACKAGING.md`

**Checkpoint**: the solution builds, the Dependency Rule holds, and exactly three projects may start a process.

---

## Phase 2: Foundational — the runner, the store, and the fifth Git subcommand

**Purpose**: Everything every story needs. Nothing here is user-visible; all of it is load-bearing.

**⚠️ CRITICAL**: No story work begins until T023 and T024 pass. A subprocess with permission to edit
source that cannot yet be killed is not something to develop against.

### Domain and store

- [X] T009 [P] `src/Backstory.Domain/Agent/AgentProfile.cs` — sealed record: `Label`, `Command`, `Args`, `Cwd`, `Stdin`, with `[JsonPropertyName]` mapping to the snake_case wire names of [contracts/agent-profile.md](./contracts/agent-profile.md). No endpoint, key, model or timeout field — see that contract's closing section
- [X] T010 [P] `src/Backstory.Domain/Agent/RunOutcome.cs` — `completed | failed | stopped | failed_to_start` with `[JsonStringEnumMemberName]`, following `CaseStatus`
- [X] T011 [P] `src/Backstory.Domain/Agent/RunRecord.cs` — what a run is once it has ended, as a sealed record
- [X] T012 Register the new types in the source-generated `AnalysisJsonContext` (or a sibling context); reflection-based serialisation throws under AOT
- [X] T013 Add the `runs.outcome` column in `src/Backstory.Memory/StoreSchema.cs` by the idempotent `pragma_table_info` pattern `AddLastUsedAt` already uses — a store from Week 2 or 3 must gain it without losing a row
- [X] T014 Update `specs/002-git-ranking-brief/contracts/store-schema.sql` in the same change, and extend `tests/Backstory.Tests/StoreSchemaContractTests.cs` — the store's shape is a contract and a test reads it
- [X] T015 `CaseStore.SaveAgentProfile` / `ReadAgentProfile` in `src/Backstory.Memory/CaseStore.cs`, into the `projects.agent_profile_json` column Week 2 provided
- [X] T016 Replace `CaseStore.RecordRun` with `StartRun` (returns the run id) and `CompleteRun` (outcome, exit code, output, diff, explanation) in `src/Backstory.Memory/CaseStore.cs`; the existing method records a send with no way to say how it ended
- [X] T017 [P] `CaseStore.MarkSolved(projectRoot, caseId, at)` beside the existing signature-matching overload — a person looking at one case is not the CLI's `--mark-solved`
- [X] T018 [P] `CaseStore.ListRunsForCase(projectRoot, caseId)` in `src/Backstory.Memory/CaseHistory.cs`, scoped to the project by the same rule as `FindPrior`

### The fifth Git subcommand

- [X] T019 Add `status` to the allowlist in `src/Backstory.Git/GitCommand.cs`. A file the agent *created* is invisible to `git diff`, and FR-025 says every changed file appears
- [X] T020 Update `CLAUDE.md` and `specs/002-git-ranking-brief/contracts/cli.md` in the same change — both say "four", the allowlist's own docstring says adding to it is a constitutional question, and answering it quietly would be worse than the gap
- [X] T021 Extend `tests/Backstory.Tests/GitCommandTests.cs`: `status` is permitted, every write subcommand is still refused, and `--porcelain` output is parsed rather than the human format
- [X] T022 `src/Backstory.Git/WorkingTreeSnapshot.cs` — one snapshot of the tree from `diff` plus `status --porcelain`, including untracked paths, comparable against another snapshot

### The runner

- [X] T023 `src/Backstory.Agent/ProcessGroup.cs` — a Windows job object with kill-on-close so descendants die even if Backstory is killed rather than closed; process-group kill as the fallback elsewhere, with the platform gap recorded in the file's own remarks (R3)
- [X] T024 `src/Backstory.Agent/AgentProcess.cs` — start in the configured working directory, **never through a shell**, arguments as an array; stream stdout and stderr as bytes arrive rather than by line, so a spinner does not leave the panel blank; `Kill(entireProcessTree: true)` with no graceful window
- [X] T025 `src/Backstory.Agent/AgentInvocation.cs` — profile plus brief to an argument vector: standard input by default, `{brief}` or `{brief_path}` substituted **on the parsed array**, at most one placeholder, and a refusal naming the budget when a `{brief}` argument would exceed the command-line limit (FR-010a). Never truncate
- [X] T026 `src/Backstory.Agent/OutputBuffer.cs` — append-only, offset-addressable, holding 2 MB and discarding the oldest first, reporting how much was dropped so a client polling from a stale offset is told rather than silently resynced
- [X] T027 `src/Backstory.Ui/RunSession.cs` — at most one live run per case (FR-021), held in memory only, ended when the host exits. A row claiming a process is running is a lie the moment this host does what it is designed to do

**Checkpoint**: an agent can be started, streamed and killed from a test. Nothing is on screen yet.

---

## Phase 3: User Story 1 — Hand the case to my agent and watch it work (Priority: P1) 🎯 MVP

**Goal**: The pinned action names the agent and its cost, one click sends the brief, and the agent's
work appears while it happens.

**Independent Test**: With an agent configured, analyse a real failure, activate the action, and
confirm output appears progressively and that what was sent matches what the preview showed.

### Tests for User Story 1

- [X] T028 [P] [US1] `tests/Backstory.Tests/AgentProcessTests.cs` — the argument vector is exactly what was configured; no shell; all three brief placements; a brief containing quotes, newlines and a semicolon stays one argument
- [X] T029 [P] [US1] `tests/Backstory.Tests/OutputBufferTests.cs` — 2 MB retained, oldest dropped, `dropped_bytes` correct, a poll from an offset behind the buffer start is told what it missed
- [X] T030 [P] [US1] `tests/Backstory.Tests/RunApiTests.cs` — `POST /api/run` and `GET /api/run/{id}` against [contracts/run-api.md](./contracts/run-api.md), including 409 on a second run and 422 on a brief that will not fit

### Implementation for User Story 1

- [X] T031 [P] [US1] `src/Backstory.Agent/OutputClassifier.cs` — a fixed set of line shapes to labelled rows with a plain-line fallback; deterministic, never inferring meaning (R5, Principle I)
- [X] T032 [P] [US1] `tests/Backstory.Tests/OutputClassifierTests.cs` — identical output for identical input, unrecognised lines fall through, and nothing it emits is markup
- [X] T033 [US1] `src/Backstory.Ui/Handlers/RunHandler.cs` — `POST /api/run`: compose the brief, write `.backstory/briefs/<case-id>.md`, `StartRun`, then start the process. The clock is read here, once, and passed inward
- [X] T034 [US1] `GET /api/run/{id}?from=` in the same handler — state, outcome, appended bytes, `next`, `dropped_bytes`. This poll is also the heartbeat
- [X] T035 [US1] Register both routes in `src/Backstory.Ui/Router.cs`, the only place HTTP is spoken
- [X] T036 [US1] `src/Backstory.Ui/wwwroot/render/activity.js` — classified rows through `render/text.js`, and the raw toggle beside them
- [X] T037 [US1] `src/Backstory.Ui/wwwroot/run.js` — the poll loop, progressive append, the dropped-output notice in the place the content would have been
- [X] T038 [US1] The pinned action in `src/Backstory.Ui/wwwroot/render/analysis.js`: name the agent, state the estimate against the budget, and put the exact brief behind an inline disclosure — **nothing is sent until the action is activated** (FR-007, FR-008)
- [X] T039 [US1] Privacy indicator in `src/Backstory.Ui/wwwroot/app.js`: "Shared with <agent>" once a brief has left, with the click-through record of exactly what was sent (FR-012, Principle VII)
- [X] T040 [US1] Add `run.js` and `render/activity.js` to `StaticAssets.Names` in `src/Backstory.Ui/StaticAssets.cs`; `UiAssetTests` fails until they are there
- [X] T041 [US1] Extend `tests/Backstory.Tests/RenderSafetyTests.cs` — agent output carrying `<script>`, an event-handler attribute and a fake tool row renders as characters

**Checkpoint**: AC-9's first half. A developer can hand a case to their agent and watch it work.

---

## Phase 4: User Story 2 — Read what changed and why (Priority: P2)

**Goal**: A finished run becomes a result — one line, a diff read from disk, the agent's own words.

**Independent Test**: Run an agent that edits one file and creates another; confirm both appear as
rendered diffs with an explanation, and that the four actions work.

### Tests for User Story 2

- [X] T042 [P] [US2] `tests/Backstory.Tests/SolutionTests.cs` — a changed file, a created file, a run that changed nothing, a file the developer edited during the run, and a binary file that cannot be rendered
- [X] T043 [P] [US2] Extend `tests/Backstory.Tests/JsonContractTests.cs` to load and evaluate [contracts/solution.schema.json](./contracts/solution.schema.json) against real solution documents, exactly as it does the analysis schema

### Implementation for User Story 2

- [X] T044 [P] [US2] `src/Backstory.Agent/ExplanationExtractor.cs` — the trailing portion after the last classified activity row, capped; null when there is nothing to extract. Extracted, never summarised (R7)
- [X] T045 [US2] `src/Backstory.Agent/SolutionComposer.cs` — the summary line from facts Backstory holds (error type, outcome, file count) and never from the agent's prose; changed files from the two snapshots, described as changes *during the run*
- [X] T046 [US2] `CompleteRun` wiring in `RunHandler`: take the after-snapshot when the process exits, record outcome, exit code, output, diff and explanation
- [X] T047 [US2] `GET /api/run/{id}/solution` in `src/Backstory.Ui/Handlers/RunHandler.cs`, 409 while the run is still going
- [X] T048 [US2] `POST /api/run/{id}/follow-up` — a **new** run with the note included; the previous run's record is untouched
- [X] T049 [US2] Carry the follow-up note inside the untrusted block in `src/Backstory.Brief/BriefComposer.cs` (FR-048) — the preamble is not user-editable, and this is where that would first stop being true
- [X] T050 [US2] `src/Backstory.Ui/Handlers/SolveHandler.cs` — `POST /api/cases/{id}/solved`, idempotent
- [X] T051 [US2] `src/Backstory.Ui/wwwroot/solution.js` — screen 3: summary, diffs through the existing `render/diff.js`, explanation as prose through `render/text.js`
- [X] T052 [US2] Wire "Open in IDE" through the existing `render/openin.js`, at the changed line
- [X] T053 [US2] Place the run notices in `src/Backstory.Ui/wwwroot/solution.js` (not `render/notices.js`, whose table is keyed to `CapKind` — these are things a *run* did not produce, not caps the analysis hit)
- [X] T054 [US2] Add `solution.js` to `StaticAssets.Names`

**Checkpoint**: AC-9 complete. A developer who did not watch can read what happened.

---

## Phase 5: User Story 3 — Stop it (Priority: P3)

**Goal**: The developer ends a run, and everything it started ends with it.

**Independent Test**: Start an agent that starts children, press Stop, and time the tree's
disappearance. Then close the application mid-run and confirm nothing survives.

### Tests for User Story 3

- [X] T055 [P] [US3] `tests/Backstory.Tests/ProcessLifetimeTests.cs` — a stopped run's process **and its children** are gone within 1 second, measured, not asserted loosely (SC-003)
- [X] T056 [P] [US3] Orphan test in the same file: the host exiting kills a live run and its tree (SC-004, FR-020)

### Implementation for User Story 3

- [X] T057 [US3] `POST /api/run/{id}/stop` in `src/Backstory.Ui/Handlers/RunHandler.cs`, returning **after** the tree is gone so the bound is measurable from the caller
- [X] T058 [US3] Stop control in `src/Backstory.Ui/wwwroot/run.js`, visible without scrolling while a run is live
- [X] T059 [US3] Kill any live run on host exit in `src/Backstory.Ui/LocalHost.cs` / `src/Backstory.Cli/ServeCommand.cs`, on the ordinary exit path and on the lifetime timeout — a run does not extend the host's life (R9)
- [X] T060 [US3] Render a stopped run as stopped: the `run_incomplete` notice, and a plain statement that edits already made are still on disk (US3 scenario 5). Backstory cannot undo them without writing to source

**Checkpoint**: AC-10.

---

## Phase 6: User Story 4 — Tell it which agent I use, or use none (Priority: P4)

**Goal**: Configure an agent from what is on this machine — or configure none, and keep the product.

**Independent Test**: With no agent, the primary action copies a valid brief; configure a detected
one and the action changes; configure a command that does not exist and the failure is stated.

### Tests for User Story 4

- [X] T061 [P] [US4] `tests/Backstory.Tests/AgentProfileTests.cs` — validation from [contracts/agent-profile.md](./contracts/agent-profile.md): unresolvable command, missing `cwd`, two placeholders, empty label
- [X] T062 [P] [US4] Fallback test: with no profile configured, every endpoint behaves and the primary action is Copy brief (AC-11, SC-005)

### Implementation for User Story 4

- [X] T063 [P] [US4] `src/Backstory.Agent/AgentDetector.cs` — which known commands resolve on `PATH`. Reports; never configures
- [X] T064 [US4] `src/Backstory.Ui/Handlers/AgentHandler.cs` — `GET`, `POST` and `DELETE /api/agent`, with validation failures returned in the words the contract fixes
- [X] T065 [US4] Register the routes in `src/Backstory.Ui/Router.cs`
- [X] T066 [US4] `src/Backstory.Ui/wwwroot/render/agent.js` — the chooser: detected entries, a manual option, and Skip
- [X] T067 [US4] Offer the question during first run in `src/Backstory.Ui/wwwroot/chooser.js`, skippable, no modal (Section 3.1, FR-050)
- [X] T068 [US4] Keep Copy brief as the primary action whenever no profile is configured, in `src/Backstory.Ui/wwwroot/render/analysis.js` — a live action, never a disabled one (FR-013)
- [X] T069 [US4] State a start failure on the same screen and fall back to Copy brief (FR-006)
- [X] T070 [US4] Add `render/agent.js` to `StaticAssets.Names`

**Checkpoint**: AC-11.

---

## Phase 7: User Story 5 — This happened before (Priority: P5)

**Goal**: A recurring error arrives with its own history, and the agent is told too.

**Independent Test**: Solve a case, re-paste the same error with different variable parts, and
confirm the prior resolution appears before the agent is offered and inside the brief.

### Tests for User Story 5

- [X] T071 [P] [US5] Extend `tests/Backstory.Tests/CaseMemoryTests.cs` — a solved prior surfaces with what changed; an unsolved one is not presented as a resolution (FR-037); another project's case is never recalled (FR-035)
- [X] T072 [P] [US5] Signature test: the same error differing only in numbers, identifiers, paths and timestamps matches (SC-009)

### Implementation for User Story 5

- [X] T073 [US5] Extend `PriorOccurrence` in `src/Backstory.Domain/Memory/PriorOccurrence.cs` with what the agent changed, drawn from the solved run
- [X] T074 [US5] Populate it in `src/Backstory.Memory/CaseStore.cs` from `ListRunsForCase`, scoped to the project
- [X] T075 [US5] Render the banner above the suspects in `src/Backstory.Ui/wwwroot/render/analysis.js` — before the agent is offered, which is the whole of AC-12
- [X] T076 [US5] Add the prior resolution to the brief in `src/Backstory.Brief/BriefComposer.cs`, in the "Seen before" section the format contract already reserves, inside the boundary
- [X] T077 [US5] Show solved state in the recent-case list in `src/Backstory.Ui/wwwroot/input.js` and in `CasesHandler`
- [X] T078 [US5] Extend `tests/Backstory.Tests/BriefTests.cs` — the prior resolution appears, wrapped, and the brief still fits the budget

**Checkpoint**: AC-12.

---

## Phase 8: User Story 6 — Catch the failure where it happened (Priority: P6)

**Goal**: `bst <command>` — invisible on success, a case on failure.

**Independent Test**: A passing command produces byte-identical output, the same exit code and no
case; a failing one leaves exactly one case and prints where to read it.

### Tests for User Story 6

- [X] T079 [P] [US6] `tests/Backstory.Tests/WrapperTests.cs` — exit code passed through for 0, 1 and 130; stdout and stderr byte-identical; nothing captured and the store never opened on success (SC-011)
- [X] T080 [P] [US6] Failure test in the same file: exactly one case, its captured input is the command's output, and the printed line names the case (SC-012)

### Implementation for User Story 6

- [X] T081 [US6] `src/Backstory.Wrapper/WrappedCommand.cs` — argv as an array, never a shell; stdin inherited; stdout and stderr piped through and teed in arrival order; the child's exit code returned
- [X] T082 [US6] `src/Backstory.Wrapper/CapturedRun.cs` — what a failed command leaves: the captured text and the command that produced it, bounded by the existing input cap
- [X] T083 [US6] Wrapper mode in `src/Backstory.Cli/CommandLineOptions.cs`: everything after the first non-option token is the developer's command, with `--` ending Backstory's own options
- [X] T084 [US6] Wire it in `src/Backstory.Cli/Program.cs` — analyse and record on failure, pass the exit code through always, and open the store only when there is something to record
- [X] T085 [US6] Print the one line on failure and **start nothing** (FR-040): `✗ exit 1 — captured 340 lines → case 12 · http://127.0.0.1:7717/`. The word "log" appears nowhere in it
- [X] T086 [US6] Extend `tests/Backstory.Tests/ExitCodeTests.cs` for wrapper mode, and confirm no process survives the wrapper's exit (FR-043)

**Checkpoint**: both input modes of Section 4 exist.

---

## Phase 9: Polish and the release gate

- [X] T087 [P] Extend `tests/Backstory.Tests/FileDisciplineTests.cs` and the write-surface test: the file-write ban still holds everywhere but `Backstory.Memory` and `Backstory.Cli`, with both new projects covered (SC-014)
- [X] T088 [P] Extend `tests/Backstory.Tests/UntrustedBoundaryTests.cs` — agent output and a follow-up note both arrive inside the boundary under the standing preamble (SC-015)
- [X] T089 [P] Extend `tests/Backstory.Tests/PerformanceTests.cs` — idle memory under 200 MB with a run past the 2 MB bound, cold start still under 2 s (SC-016)
- [X] T090 Update `CLAUDE.md`: three confined process projects, the two new ban lists, the fifth Git subcommand, and the agent-loop paragraph replacing "arrives in Week 4"
- [X] T091 Update `PACKAGING.md` with the new binary size and the job-object platform note
- [X] T092 Walk [quickstart.md](./quickstart.md) end to end on a real failure in a real repository, including the packet capture with an agent running (SC-013)
- [X] T093 Walk AC-1 through AC-15 in one sitting, recording the result of each — the eleven inherited criteria are on the list because a gate that tests only the new work ships a regression
- [X] T094 Resolve the Discard question: it currently closes the result only, recorded as an assumption in [spec.md](./spec.md). Either confirm it, or make it mark the case discarded and add the endpoint

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (Phase 1)**: no dependencies
- **Foundational (Phase 2)**: needs Setup; **blocks every story**
- **US1 (Phase 3)**: needs Foundational. The MVP
- **US2 (Phase 4)**: needs US1 — a solution is what a finished run becomes
- **US3 (Phase 5)**: needs Foundational only. Independent of US2, and worth doing early in practice
- **US4 (Phase 6)**: needs Foundational. Independent of US1–US3, though US1 is easier to demonstrate once it exists
- **US5 (Phase 7)**: needs Foundational, and needs US2 for "what was changed last time" to have a source
- **US6 (Phase 8)**: needs Setup only. **Fully independent** — it touches no agent code
- **Polish (Phase 9)**: needs everything

### The honest ordering

US1 → US2 is the only hard chain in the middle of the week, and US3 should not wait for its phase
number: developing US1 means starting processes that edit source, and T023/T024 exist so that is
survivable. US6 can be built by anyone at any point after Phase 1.

### Parallel opportunities

- T004, T005 and T008 in Setup
- T009, T010, T011, T017, T018 in Foundational
- Every test task marked [P] within its story
- US6 alongside anything, from Phase 2 onwards
- US4 alongside US1 and US2, by a second person

---

## Parallel Example: Foundational

```bash
# The domain types have no dependencies on each other:
Task: "AgentProfile record in src/Backstory.Domain/Agent/AgentProfile.cs"
Task: "RunOutcome enum in src/Backstory.Domain/Agent/RunOutcome.cs"
Task: "RunRecord record in src/Backstory.Domain/Agent/RunRecord.cs"

# And the two store queries touch different methods:
Task: "CaseStore.MarkSolved(projectRoot, caseId, at)"
Task: "CaseHistory.ListRunsForCase(projectRoot, caseId)"
```

---

## Implementation Strategy

### MVP (US1 only)

1. Phase 1 — two projects, two lists
2. Phase 2 — the runner, the store, the fifth subcommand
3. Phase 3 — run and watch
4. **Stop and validate**: a real agent, a real failure, output on screen while it works

At that point the loop exists and nothing else does. It is not shippable — a run that cannot be
stopped is not acceptable — which is why US3 is the first thing after it in practice, whatever its
priority number says.

### Incremental delivery

1. Setup + Foundational → an agent can be started and killed from a test
2. + US1 → the loop, watchable
3. + US3 → the loop, stoppable. **This is the first defensible demo**
4. + US2 → the loop, readable. AC-9 complete
5. + US4 → usable by someone who is not you, and by someone with no agent at all
6. + US5 → the store starts paying back
7. + US6 → the second input mode
8. Polish → AC-1 through AC-15, in one sitting, on a real failure

### Notes

- [P] means different files and no dependency on an incomplete task
- Commit after each task or logical group
- Every task inherits `CLAUDE.md`; the four rules at the top of this file are the ones this week is
  most likely to break
- If a task requires an interface to be introduced, stop: that is Principle IX, and the answer is
  almost certainly a second constructor rather than an abstraction

---

## Phase 10: Convergence

Found by assessing the code against this feature's spec, plan and constitution after the release
gate passed. The gate walks acceptance criteria; these are requirements and principles the criteria
do not reach.

- [X] T095 **CRITICAL** — Add the click-through record of exactly what was sent, per Constitution VII, FR-011 and FR-012 (`missing`). The store keeps `runs.brief_text`, but no endpoint exposes it and `src/Backstory.Ui/wwwroot/run.js` offers only a tooltip: the privacy indicator says a brief was shared and gives the developer no way to read it. Principle VII names this specifically — *"a click-through record of exactly what was sent once a brief leaves the machine"* — and it is the promise the whole privacy posture rests on
- [X] T096 Strip terminal control sequences from agent output before it is displayed, per FR-016 and US1/AC5 (`missing`). `Sanitizer` is internal to `Backstory.Parsing` and nothing on the run path calls it, so an agent's ANSI colour reaches `render/activity.js` as literal escape characters. Test-runner output is full of them, which makes this the common case rather than the exotic one
- [X] T097 Keep the brief copyable when an agent **is** configured, per FR-013 (`missing`). `app.js` makes the pinned action "Fix with <agent>" and `copyBriefToClipboard` is then reachable only from the run-failure screen. FR-013 says *whether or not* an agent is configured, and a developer who wants to hand the brief to something else should not have to remove their agent to do it
- [X] T098 Open a changed file at its first changed line, per US2/AC4 (`partial`). `src/Backstory.Ui/wwwroot/solution.js` passes a hard-coded line 1 to `openInEditor`; the hunk headers in the file's own diff already carry the answer
- [X] T099 Distinguish an agent that is waiting from one that is working, per the spec's Edge Cases (`partial`). `run.js` says "Waiting for the agent…" only while no output has arrived; after that a stalled run looks identical to a busy one. The developer must be able to tell, because the difference decides whether they press Stop
- [ ] T100 **Needs administrator — the one task not completed.** Take the packet capture AC-14 and SC-013 ask for, with a full agent run inside it, per quickstart Scenario 9 (`partial`). The unelevated substitute was done and recorded there: across a full session `backstory.exe` held zero TCP connections and zero UDP endpoints, sampled every 100 ms. That observes the stack rather than the source, which is stronger than reading the ban lists — but it samples, and a capture does not. One elevated `pktmon` run closes it. The release gate verified the guarantee structurally — every ban list forbids every outbound type — which is evidence about the code rather than about the wire, and AC-14 is written as an observation of the wire
- [X] T101 Record `Backstory.Briefs` in `plan.md`'s source tree and Complexity Tracking table (`unrequested`). The project was added after the plan was written, to resolve the `{brief_path}` question, and it holds one of the three file-write permissions. A write capability the plan does not mention is exactly what the Complexity Tracking table exists to prevent
