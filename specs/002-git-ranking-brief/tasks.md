# Tasks: Git Evidence, Suspect Ranking, and the Brief

**Input**: Design documents from `/specs/002-git-ranking-brief/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/](./contracts/)

**Tests**: **Included and mandatory**, as in Week 1. The constitution requires parsing and resolution
to be tested against real material, and this week extends that: Git-facing tests build real
throwaway repositories and run real Git against them. A fake would test the fake, and the whole
question here is whether Git behaves as the design assumes.

**Architecture and style**: Every task is bound by [`CLAUDE.md`](../../CLAUDE.md) — Clean
Architecture, Native AOT constraints, error handling, C# style, file discipline. Two rules matter
more than usual this week:

- **No new interfaces.** The codebase has none of its own and this feature keeps it that way. Four
  new projects, zero abstractions between them.
- **The Dependency Rule is enforced by the compiler**, through `ProjectReference`. `Ranking` and
  `Brief` reference `Domain` only, and that purity is what makes the untrusted-boundary and
  budget-reduction rules testable from a string.

**Organization**: Grouped by user story so each is independently implementable and testable.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: US1 Git evidence · US2 ranking · US3 brief · US4 case memory

## Path Conventions

Four new projects under `src/`, tests in `tests/Backstory.Tests/`. Requirement identifiers `FR-0xx`
and `SC-0xx` refer to **this feature's** spec, not Week 1's.

---

## Phase 1: Setup — projects and the ban narrowing

**Purpose**: Create the four projects, wire the Dependency Rule, and narrow the three Week 1 bans
under test.

- [X] T001 Create `src/Backstory.Ranking` (references `Backstory.Domain` only) and add it to `Backstory.sln`
- [X] T002 Create `src/Backstory.Brief` (references `Backstory.Domain` only) and add it to `Backstory.sln`
- [X] T003 Create `src/Backstory.Git` (references `Backstory.Domain` only) and add it to `Backstory.sln`
- [X] T004 Create `src/Backstory.Memory` (references `Backstory.Domain` only), add `Microsoft.Data.Sqlite`, and add it to `Backstory.sln`
- [X] T005 Reference the four new projects from `src/Backstory.Analysis` and `tests/Backstory.Tests`, keeping every arrow pointing inward
- [X] T006 Narrow the process ban: permit `System.Diagnostics.Process` in `Backstory.Git` alone via a per-project `BannedSymbols.Git.txt`, selected in `Directory.Build.targets`, leaving the repository-wide ban in force for the other eight projects
- [X] T007 Narrow the file-write ban: permit writes in `Backstory.Memory` and `Backstory.Cli` only, by the same mechanism
- [X] T008 Narrow the clock ban: permit `DateTime.UtcNow` in `Backstory.Cli` alone, so the analysis is told the time rather than reading it
- [X] T009 Assert the narrowing holds, in `tests/Backstory.Tests/BanNarrowingTests.cs`: `Process` appears in exactly one project, clock reads in exactly one, and no `.cs` file outside `Memory`/`Cli` writes a file. **This is the task that keeps T006-T008 from silently widening later**
- [X] T010 [P] Verify AOT still publishes with SQLite linked, and record the binary size delta in `quickstart.md`

**Checkpoint**: the solution builds, the Dependency Rule holds, and the bans are narrow and tested.

---

## Phase 2: Foundational — domain types and the Git boundary

**Purpose**: The types every story needs, and the subprocess boundary US1 rests on.

**⚠️ CRITICAL**: No user story work begins until the Git boundary is safe. It is the only new
capability in the product that can touch the developer's repository.

### Domain types (pure, no logic)

- [X] T011 [P] Define `GitAvailability`, `LineAttribution`, `CommitSummary`, `WorkingChange`, `GitEvidence` in `src/Backstory.Domain/Git/`, with wire names snake_case per the schema
- [X] T012 [P] Define `SignalKind` (closed set, weights 100/50/25 per research R4), `Signal`, `Suspect` in `src/Backstory.Domain/Ranking/`
- [X] T013 [P] Define `ErrorSignature`, `PriorOccurrence`, `CaseStatus` in `src/Backstory.Domain/Memory/`
- [X] T014 [P] Define `Brief`, `Reduction`, `ReductionKind` in `src/Backstory.Domain/Brief/`
- [X] T015 Add `Suspect.Validate()` asserting **score equals the sum of its signals' weights**, and `GitEvidence.Validate()` asserting a non-`available` availability always carries a reason, in `src/Backstory.Domain/`
- [X] T016 Extend `AnalysisResult` with `GitEvidence`, `Suspects`, `PriorOccurrence`, and register the new types in `AnalysisJsonContext` — **source-generated, since reflection-based serialisation throws under AOT**

### The Git boundary (the highest-stakes code this week)

- [X] T017 Implement the subprocess runner in `src/Backstory.Git/GitCommand.cs`: argument array never a shell, allowlist of `rev-parse`/`blame`/`log`/`diff`, `--no-pager`, `--` before paths, per-invocation timeout, stdout cap
- [X] T018 Set the fixed environment in `src/Backstory.Git/GitCommand.cs`: `GIT_OPTIONAL_LOCKS=0` (stops the index lock — the one way a read command writes), `GIT_CONFIG_NOSYSTEM=1`, `LC_ALL=C`, `TZ=UTC`, hooks disabled
- [X] T019 [P] Test the allowlist rejects every write subcommand — `add`, `commit`, `checkout`, `stash`, `reset`, `clean`, `fetch`, `push`, `gc` — in `tests/Backstory.Tests/GitCommandTests.cs`
- [X] T020 [P] Test that a path containing a shell metacharacter is passed through safely, in `tests/Backstory.Tests/GitCommandTests.cs`
- [X] T021 Build the real-repository test fixture in `tests/Backstory.Tests/GitRepositoryFixture.cs`: creates a temp repo, commits, and can produce uncommitted and staged edits on demand
- [X] T022 Detect the work tree and repository root via `rev-parse`, degrading with a named reason, in `src/Backstory.Git/GitProbe.cs`

**Checkpoint**: Backstory can ask Git questions and provably cannot tell it to do anything.

---

## Phase 3: User Story 1 — See what changed recently (Priority: P1) 🎯 MVP

**Goal**: For each implicated file, report who last changed the failing line, what has been committed
recently, and what is uncommitted.

**Independent Test**: Edit the failing line without committing; confirm the analysis names the last
author and date, lists recent commits, and shows the uncommitted diff (quickstart: the demo,
scenarios 1 and 2).

### Tests for User Story 1 ⚠️

> Write these first against the real-repository fixture and confirm they fail.

- [X] T023 [P] [US1] Test line attribution against a real repository, including the uncommitted case where Git reports the all-zero commit, in `tests/Backstory.Tests/GitBlameTests.cs`
- [X] T024 [P] [US1] Test recent-commit listing honours the window and orders newest first, in `tests/Backstory.Tests/GitHistoryTests.cs`
- [X] T025 [P] [US1] Test `touches_failing_line` is true only when the diff covers the failing line, and **stays true after `git add`** — staged work is still uncommitted, and saying otherwise is wrong exactly when the developer is mid-fix — in `tests/Backstory.Tests/GitDiffTests.cs`
- [X] T026 [P] [US1] Test each degradation path names its reason: not a repository, git absent, query failed, timed out, in `tests/Backstory.Tests/GitDegradationTests.cs`
- [X] T027 [US1] **Test the repository is byte-identical after a run** (SC-010) — hash `.git` before and after, and assert `HEAD` and `status --porcelain` are unchanged — in `tests/Backstory.Tests/GitReadOnlyTests.cs`

### Implementation for User Story 1

- [X] T028 [P] [US1] Parse `blame --line-porcelain -L n,n` into `LineAttribution`, in `src/Backstory.Git/BlameReader.cs`
- [X] T029 [P] [US1] Read recent commits with `log --since --format` into `CommitSummary`, in `src/Backstory.Git/HistoryReader.cs`
- [X] T030 [US1] Read `diff` and `diff --cached` into `WorkingChange`, and determine whether the hunks cover the failing line, in `src/Backstory.Git/WorkingChangeReader.cs`
- [X] T031 [US1] Compose per-file evidence and enforce the stage time and size budgets, emitting a notice when either fires, in `src/Backstory.Git/GitEvidenceReader.cs`
- [X] T032 [US1] Add the Git stage to the pipeline after resolution, skipped under `--no-git`, in `src/Backstory.Analysis/AnalysisPipeline.cs`
- [X] T033 [US1] Redact commit subjects, author names and diffs before they leave the stage — **captured text from a repository is captured text** (FR-029) — in `src/Backstory.Analysis/AnalysisPipeline.cs`
- [X] T034 [US1] Render Git evidence in the text output, with the uncommitted diff visually prominent per Build Spec 7.3, in `src/Backstory.Cli/TextRenderer.cs`
- [X] T035 [US1] Add `--no-git` and `--since` to the command surface, in `src/Backstory.Cli/CommandLineOptions.cs`

**Checkpoint**: the product demo works — paste a trace, see your own failing line and the fact that
you edited it minutes ago without committing.

---

## Phase 4: User Story 2 — Know which suspect to look at first (Priority: P2)

**Goal**: Order suspects by score from the fixed signal set, showing the signals that produced each
position.

**Independent Test**: Two implicated files, one with an uncommitted edit to the failing line; confirm
it ranks first with the deciding signals shown (quickstart scenario 3).

### Tests for User Story 2 ⚠️

- [X] T036 [P] [US2] Test each signal fires exactly when its condition holds and not otherwise, in `tests/Backstory.Tests/SignalTests.cs`
- [X] T037 [P] [US2] **Test score equals the sum of its signals for every suspect** — a score exceeding its stated reasons is a confidence value in disguise, which FR-013 forbids — in `tests/Backstory.Tests/RankingTests.cs`
- [X] T038 [P] [US2] Test ordering: line-level beats file-level beats mere membership; ties break by frame ordinal and are stable across runs, in `tests/Backstory.Tests/RankingTests.cs`
- [X] T039 [P] [US2] Test a suspect with no signals is still listed (FR-014), in `tests/Backstory.Tests/RankingTests.cs`

### Implementation for User Story 2

- [X] T040 [P] [US2] Evaluate the six signals against a resolved frame, its Git evidence and the supplied clock, in `src/Backstory.Ranking/SignalEvaluator.cs`
- [X] T041 [US2] Write the human sentence for each signal — "you changed this line and have not committed it" — in `src/Backstory.Ranking/SignalEvaluator.cs`. **Deviation**: the plan named a separate `SignalDescriptions.cs`; the sentences live beside the conditions that produce them instead, because separating a signal's rule from its explanation is how the two drift apart
- [X] T042 [US2] Score and rank suspects, breaking ties by ordinal, in `src/Backstory.Ranking/SuspectRanker.cs`
- [X] T043 [US2] Add the ranking stage to the pipeline after Git evidence, in `src/Backstory.Analysis/AnalysisPipeline.cs`
- [X] T044 [US2] Render ranked suspects with their signals as labelled chips per Build Spec 7.3, in `src/Backstory.Cli/TextRenderer.cs`

**Checkpoint**: the ranking is an argument the developer can agree or disagree with, not a verdict.

---

## Phase 5: User Story 3 — Hand the agent a complete brief (Priority: P3)

**Goal**: One compact Markdown document, inside a token budget, with captured text sealed behind the
untrusted-content boundary. **This is the week's demonstrable outcome.**

**Independent Test**: Generate a brief for a real error; confirm section order, absolute paths, token
estimate, boundary, and footer (quickstart scenarios 6, 7, 8).

### Tests for User Story 3 ⚠️

- [X] T045 [P] [US3] **Test a fence never closes early**: captured content containing the delimiter must lengthen the fence, not escape the block — a fixed delimiter is defeated by anyone who has read the format, and the failure is silent — in `tests/Backstory.Tests/UntrustedBoundaryTests.cs`
- [X] T046 [P] [US3] Test the preamble is first and is never reduced, in `tests/Backstory.Tests/BriefTests.cs`
- [X] T047 [P] [US3] Test no captured text appears outside a labelled block, for a brief built from every content type, in `tests/Backstory.Tests/UntrustedBoundaryTests.cs`
- [X] T048 [P] [US3] Test token estimation is deterministic and errs high, in `tests/Backstory.Tests/TokenEstimateTests.cs`
- [X] T049 [P] [US3] Test reduction follows the documented order and the footer names what was dropped, in `tests/Backstory.Tests/BriefReductionTests.cs`
- [X] T050 [P] [US3] Test every path in the brief is absolute (FR-023), in `tests/Backstory.Tests/BriefTests.cs`

### Implementation for User Story 3

- [X] T051 [P] [US3] Implement the adaptive fence — scan content, lengthen until it does not occur within — in `src/Backstory.Brief/UntrustedBlock.cs`
- [X] T052 [P] [US3] Implement token estimation per research R7, always reported as an estimate, in `src/Backstory.Brief/TokenEstimator.cs`
- [X] T053 [US3] Compose the brief in the fixed section order of `contracts/brief-format.md`, in `src/Backstory.Brief/BriefComposer.cs`
- [X] T054 [US3] Implement budget reduction in the documented order, recording each `Reduction`, in `src/Backstory.Brief/BriefReducer.cs`
- [X] T055 [US3] Write the footer: estimate, redaction count, and what was omitted — stated in the document because the agent is the party that needs to know its evidence is partial — in `src/Backstory.Brief/BriefComposer.cs`
- [X] T056 [US3] Write the brief to `.backstory/briefs/<case-id>.md` behind a path guard that refuses any target outside `.backstory/`, in `src/Backstory.Cli/BriefWriter.cs`
- [X] T057 [US3] Add `--brief` and `--budget` to the command surface, printing the brief to stdout, in `src/Backstory.Cli/`
- [X] T058 [US3] Add `--deny-list` extending redaction with user literals and patterns, additive only — **there is still no way to disable masking** (FR-034) — in `src/Backstory.Cli/` and `src/Backstory.Resolution/Redactor.cs`

**Checkpoint**: a complete brief for a real error, printed to stdout. Week 2's demonstrable outcome.

---

## Phase 6: User Story 4 — Recognise an error I have seen before (Priority: P4)

**Goal**: Record cases, recognise a repeat by signature, and surface the earlier occurrence.

**Independent Test**: Analyse the same error twice; the second run reports the first (quickstart
scenario 9).

### Tests for User Story 4 ⚠️

- [X] T059 [P] [US4] Test signature equality: two errors differing only in a number, GUID, path or timestamp hash the same (SC-009), in `tests/Backstory.Tests/SignatureTests.cs`
- [X] T060 [P] [US4] Test signature difference: genuinely different errors do not collide — **over-normalising is the worse failure, because it recalls a resolution that has nothing to do with the problem** — in `tests/Backstory.Tests/SignatureTests.cs`
- [X] T061 [P] [US4] Test the store round-trips a case and finds it by signature, in `tests/Backstory.Tests/CaseStoreTests.cs`
- [X] T062 [P] [US4] Test project scoping: a signature recorded for one project does not surface in another (FR-019), in `tests/Backstory.Tests/CaseStoreTests.cs`
- [X] T063 [P] [US4] Test a locked or corrupt store degrades to analysis-without-memory rather than failing (FR-020), in `tests/Backstory.Tests/CaseStoreTests.cs`
- [X] T064 [P] [US4] Test the store file is left closed and unlocked after a run — **connection pooling holds the handle past dispose, which the AOT spike caught** — in `tests/Backstory.Tests/CaseStoreTests.cs`

### Implementation for User Story 4

- [X] T065 [P] [US4] Compute the error signature by normalising digits, GUIDs, hex, quoted literals, paths and timestamps, retaining the normalised text so a recall claim can be checked, in `src/Backstory.Memory/SignatureCalculator.cs`
- [X] T066 [US4] Create and migrate the schema from `contracts/store-schema.sql`, in `src/Backstory.Memory/StoreSchema.cs`
- [X] T067 [US4] Open the store with pooling disabled and a busy timeout, closing deterministically, in `src/Backstory.Memory/CaseStore.cs`
- [X] T068 [US4] Record projects, cases, frames and evidence, redacted before storage, in `src/Backstory.Memory/CaseStore.cs`
- [X] T069 [US4] Look up a prior occurrence scoped to the project, in `src/Backstory.Memory/CaseStore.cs`
- [X] T070 [US4] Add the `solved_before_in_project` signal now that memory can answer it, in `src/Backstory.Ranking/SignalEvaluator.cs`
- [X] T071 [US4] Include the prior occurrence in the brief (FR-033), in `src/Backstory.Brief/BriefComposer.cs`
- [X] T072 [US4] Add `--no-memory` and `--mark-solved` to the command surface, in `src/Backstory.Cli/CommandLineOptions.cs`
- [X] T073 [US4] Render the "seen before" banner in the text output per Build Spec 9, in `src/Backstory.Cli/TextRenderer.cs`

**Checkpoint**: the second occurrence of an error costs less than the first.

---

## Phase 7: Polish and the gates that decide whether Week 2 is done

- [X] T074 [P] Assert byte-identical output for identical input **and identical clock** (SC-013), in `tests/Backstory.Tests/GuaranteesTests.cs`
- [X] T075 [P] Assert nothing is written outside `.backstory/` and the store (FR-036), by snapshotting the project tree, in `tests/Backstory.Tests/GuaranteesTests.cs`
- [X] T076 Benchmark analysis **including Git evidence** under 2 seconds on a mid-size repository (SC-012), extending `tests/Backstory.Tests/PerformanceTests.cs` — Week 1 used 694 ms of that budget and Git is the new variable
- [X] T077 [P] Add corpus samples exercising Git evidence: a repository with an uncommitted edit to the failing line, and one with a shallow history
- [X] T078 [P] Test the edge cases from the spec: empty repository, untracked file, shallow clone, detached HEAD, mid-rebase, enormous diff, non-UTF-8 commit metadata
- [X] T079 Verify no network request during a full run including Git (FR-037, SC-014)
- [X] T080 Update `CLAUDE.md` with the narrowed bans and the four new projects, so the next session inherits the rules rather than rediscovering them
- [X] T081 Run the full `quickstart.md` validation, all eleven scenarios
- [X] T082 Re-verify Native AOT publish, record binary size and startup, and confirm the brief and store work through the native binary

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (1)** → **Foundational (2)** → **US1 (3)** → **US2 (4)** → **US3 (5)** → **US4 (6)** → **Polish (7)**

### Story dependencies — mostly sequential, and honestly so

Week 1's stories were independent. These are not, and pretending otherwise would produce a plan that
does not survive contact with the work:

- **US1** depends only on Foundational. Independently shippable and the MVP.
- **US2** needs US1: ranking with no evidence is guessing. Four of six signals come from Git.
- **US3** needs US1 and US2 for content, though the boundary and budget machinery (T045-T054) can be
  built and tested against fabricated data in parallel with either.
- **US4** is the most independent — signature, store and lookup need nothing from the others. It
  could be built first. It is last only because it delivers nothing on an error's first occurrence.

### Critical path

```
T017-T018 (Git boundary) → T028-T031 (evidence) → T040-T042 (ranking) → T053 (brief) → T081
```

The Git boundary gates everything, which is why the phase that contains it is marked critical.

### Parallel opportunities

- T001-T004 (four projects, four directories)
- T011-T014 (domain types, separate files)
- All test tasks within a story: T023-T027, T036-T039, T045-T050, T059-T064
- **T045-T052 can proceed alongside US1 and US2** — the brief's boundary and budget logic is pure and
  needs no repository, so one developer can build it against fabricated data while another does Git
- T074-T079 in Polish

---

## Implementation Strategy

### MVP — US1 only

Setup → Foundational → US1, then stop and validate. That is the Build Spec 3.3 demo: paste a trace,
see your failing line and the fact you edited it six minutes ago without committing. It is worth
demonstrating before writing another line, because if that moment does not land, the ranking and the
brief are decoration on a weak foundation.

### Incremental delivery

1. Setup + Foundational → Backstory can ask Git questions and provably cannot tell it anything
2. **+ US1 → the demo works**
3. **+ US2 →** the answer is ordered, and the order is arguable
4. **+ US3 →** the week's demonstrable outcome: a complete brief for a real error
5. **+ US4 →** the second occurrence costs less than the first
6. **+ Polish →** the gates decide whether it is done

### Parallel team strategy

The Git boundary (T017-T022) is best done by one person: it is small, it is the only code that can
touch the developer's repository, and coherence matters more than speed. After it lands, Git
evidence and the brief's pure machinery split cleanly across two people. Case memory is genuinely
separable and can run alongside from the start.

---

## Notes

- **T018 is the highest-stakes single line of configuration this week.** `GIT_OPTIONAL_LOCKS=0` is
  what stops Git taking the index lock to refresh it opportunistically — without it a "read-only"
  tool quietly writes to the repository it promised not to touch, and SC-010 fails for a reason
  nobody would guess.
- **T045 is the highest-stakes single test.** A fixed delimiter is defeated by content containing it,
  and the failure is silent: attacker text ends up outside the boundary looking like instructions.
- **T037 keeps ranking honest.** Score equals the sum of its signals, exactly. Anything else is a
  confidence value the system has not earned.
- **T009 keeps the bans narrow.** Without it, T006-T008 widen quietly over time and the guarantee
  erodes without anyone deciding to erode it.
- Redaction applies to Git output too. Commit subjects, author names and diffs are captured text like
  any other, and a connection string in a diff is still a connection string.
- The dependency-change signal (part of T040) is the one piece most safely deferred if the week runs
  short. It costs a medium-weight signal, not a wrong answer.
- Commit after each task or logical group. Stop at any checkpoint to validate a story on its own.

---

## Phase 8: Convergence

**Purpose**: Close the gap between the artefacts and the code as it stands. Appended by
`/speckit-converge` on 2026-09-08, assessed against constitution v3.0.0.

- [X] T083 **CRITICAL** Report every Git bound that fires. `GitEvidenceReader` returns `BudgetExhausted` and `AnalysisPipeline` discards it; `HistoryReader` returns `truncated` and `GitEvidenceReader` discards it; `WorkingChange.DiffTruncated` is set and never surfaced. Emit a `CapNotice` for each, in `src/Backstory.Git/GitEvidenceReader.cs` and `src/Backstory.Analysis/AnalysisPipeline.cs`, per FR-009 and Constitution VII (contradicts). **Three Git bounds currently truncate the evidence silently** — the same defect class as the Week 1 file-size cap, and the reason Principle VII exists: a developer who cannot tell "nothing changed" from "we stopped looking" has been told nothing
- [X] T084 Persist frames, evidence and runs, not only projects and cases, in `src/Backstory.Memory/CaseStore.cs` per FR-016 (missing). All five tables are created by `StoreSchema`; three are never written, so the store records that an error happened and nothing about what was found
- [X] T085 Benchmark analysis **with Git enabled** on a mid-size repository, in `tests/Backstory.Tests/PerformanceTests.cs` per SC-012 (missing). The Git stage spawns four subprocesses per resolved frame plus two probes — up to roughly 100 spawns at the 25-window cap — and Week 1 already spent 694 ms of the 2-second budget. Measure the spawn cost specifically, because if the budget is missed that is where it will have gone
- [X] T086 [P] Test the Git edge cases the spec lists: shallow clone, detached HEAD, mid-rebase, empty repository, untracked file, non-UTF-8 commit metadata, in `tests/Backstory.Tests/GitEdgeCaseTests.cs` (missing). Each must degrade with a named reason rather than failing the analysis
- [X] T087 [P] Assert determinism with **Git enabled** and a fixed clock, in `tests/Backstory.Tests/GuaranteesTests.cs` per FR-035 and SC-013 (missing). Determinism is currently asserted only with both stateful stages switched off, which tests the least interesting path
- [X] T088 [P] Validate emitted JSON against `contracts/analysis-output.schema.json` **by loading the file**, in `tests/Backstory.Tests/JsonContractTests.cs` (missing). The test currently re-lists field names by hand, which is precisely how the schema stayed at version 1 while the code emitted three properties it did not declare
- [X] T089 [P] Assert nothing is written outside `.backstory/` and the case store (FR-036), and re-verify no network request with the Git stage running (SC-014), in `tests/Backstory.Tests/GuaranteesTests.cs` (missing). Two projects may now write files where none could before
- [X] T090 Decide what `--mark-solved` should do about recording. It currently runs the full analysis first, so it records a fresh occurrence and then marks it solved, inflating `occurrence_count` by one on every invocation, in `src/Backstory.Cli/Program.cs` per FR-021 (partial). Defensible — the error did occur — but probably not what the flag implies. Either skip recording under the flag or say so in the help text
- [X] T091 [P] Update `CLAUDE.md` for Week 2: four new projects, the narrowed bans, and the clock-as-input rule, per plan (missing). It still states that `Process` is banned repository-wide and that no project may read a clock, both of which stopped being true in T006-T008 — a governing document that describes the wrong rules is worse than none
- [X] T092 Run the full `quickstart.md` validation, all eleven scenarios, and record the Week 2 exit check (missing)

**Checkpoint**: T083 is a real defect in shipped behaviour. T084 and T085 decide whether the
store and the performance budget are genuinely met rather than nominally.

## Phase 7 closure

Phase 7 was written before `/speckit-converge` restated the same gaps as T083-T092, so most of
these are the same work under two numbers. Recorded here rather than left ambiguous:

| Phase 7 | Closed by | Where |
|---|---|---|
| T074 determinism with a fixed clock | T087 | `GuaranteesTests.ProducesIdenticalOutputWithGitEnabled` |
| T075 nothing written outside `.backstory/` and the store | T089 | `GuaranteesTests.WritesNothingOutsideTheBriefDirectoryAndTheStore` |
| T078 Git edge cases | T086 | `GitEdgeCaseTests` — seven cases |
| T079 no network during a full run with Git | T089 | `GuaranteesTests.TheGitStageMakesNoNetworkRequest` |
| T080 update `CLAUDE.md` | T091 | `CLAUDE.md` |
| T081 run the quickstart | T092 | `quickstart.md`, run of 2026-09-08 |

**T077 was delivered somewhere other than where it was written.** It asked for corpus samples
exercising Git evidence — an uncommitted edit to the failing line, and a shallow history. Both are
covered, by `GitEvidenceTests` and `GitEdgeCaseTests.AShallowCloneProducesEvidenceFromTheHistoryItHas`
respectively, and by the quickstart demo against a real checkout. They are not corpus samples, and
should not be: the corpus is a parser-accuracy harness that substitutes a path manifest for the
filesystem and never touches Git, so putting repositories into it would make the SC-003 gate depend
on Git being installed to measure something Git has no part in.

**T082 Native AOT, measured 2026-09-08**: `backstory.exe` 5.3 MB, plus `e_sqlite3.dll` 1.9 MB
alongside it. Startup `--version` 91 ms min / 105 ms median / 123 ms max over ten runs, against a
2-second cold-start budget. The brief, the case store and the Git stage were all exercised through
the native binary during the quickstart run. One thing to carry forward: the native SQLite provider
ships as a separate DLL, so this is not yet literally the single binary the Build Spec asks for —
either `PublishSingleFile` or a statically linked provider closes that, and neither is a Week 2
decision.
