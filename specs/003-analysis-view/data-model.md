# Data Model: The Analysis View

**Date**: 2026-09-08 | **Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

**This feature adds no persistent entity, and changes one table by one column.** That is the
headline, and it is worth stating plainly because a screen usually brings storage with it and this
one very nearly did not.

Everything the interface shows already exists: the analysis document of features 001 and 002, and
the `projects` and `cases` tables of Build Spec Section 10, written since Week 2.

> **Revised during implementation.** This document originally said "changes no table", and the
> convergence pass found that FR-003 had made it false. The requirement is that the *chosen* project
> is remembered and reopened, and until Week 3 the store only ever heard about a project through
> `CaseStore.Record` — so "when was this last used" was derived from `MAX(cases.created_at)`, which
> has no answer for a project a developer picked, read the detection line for, and closed the window
> on. They were asked for a folder again next time, having already answered.
>
> `projects` therefore gains `last_used_at`, written on both choosing and recording. It is one
> nullable column, added by an idempotent migration, and `ListProjects` coalesces onto the old
> derived value so a store written in Week 2 keeps the order it had. The alternative was to leave
> the table alone and accept that FR-003 only holds once something has been analysed, which is a
> requirement half-kept and a screen that forgets what it was told.
>
> The claim was worth making and worth checking. A feature that adds a screen and quietly grows the
> schema is the thing this headline exists to catch; the point is that the growth was argued rather
> than assumed.

## What is read

| Shown on screen | Comes from | Already existed |
|---|---|---|
| Error type and message | `AnalysisResult.Error` | 001 |
| Suspects, scores, signals | `AnalysisResult.Suspects` | 002 |
| Source windows, failing line | `AnalysisResult.Windows` | 001 |
| Blame, recent commits, uncommitted diff | `AnalysisResult.GitEvidence` | 002 |
| Reasons a frame did not resolve | `Frame.UnresolvedReason` | 001 |
| Caps that fired | `AnalysisResult.Notices` | 001, 002 |
| Redaction chips and count | `AnalysisResult.Redaction` | 001 |
| Prior occurrence | `AnalysisResult.PriorOccurrence` | 002 |
| The raw pasted text | `AnalysisResult.RawInput` | 001 |
| Project list | `projects` table | 002 |
| Recent cases | `cases` table | 002 |
| When a project was last used | `projects.last_used_at` | **003 — see above** |

## What is new, and lives only in memory

Two things exist for one run of the application and are never written down.

**Session** — one run of the host. Holds the port it bound, the session token, and the instant of
the last heartbeat. Dies with the process. The token in particular is never written to disk, never
logged, and not recoverable after exit; a token that outlived its session would be a credential
lying around.

**PendingAnalysis** — at most one, superseded by a newer paste (FR-010). Not a queue: the developer
who pastes twice wants the second answer, and a queue would make them wait for the first.

And one that does not:

**CurrentProject** — which project the interface is pointed at. Held in memory for the run, and
written to `projects.last_used_at` the moment it is chosen. That write is what FR-003 means by
remembered, and it was the third memory-only item in this list until the convergence pass found the
requirement it left unmet.

## Queries added to `Backstory.Memory`

They live on `CaseStore.History`, a separate type, because listing things for a person is not the
same responsibility as recording them for the analysis:

- `ListProjects()` — projects by `last_used_at` descending, for the selector and for the
  one-click switch of FR-004.
- `ListRecentCases(projectRoot, limit)` — one row per distinct error for one project, newest first,
  each carrying the occurrence count of its signature. Per error rather than per occurrence: a
  developer chasing one recurring failure would otherwise open the input screen to the same error
  eight times.
- `FindCaseInput(projectRoot, caseId)` — one case's stored input, scoped to the project so a case
  from another project cannot be reached. Named for what it returns, which is the captured text and
  not a case.

The scoping on the last of these is the same rule as `FindPrior` in Week 2, for the same reason: a
recall from somebody else's codebase would be worse than no recall at all.

## One write added

`CaseStore.RememberProject(project, at)` records a project the developer chose, and nothing else —
no case, no counter, no history. The developer has not shown Backstory an error yet, and inventing a
case to carry the choice would inflate every count the store is later asked about. It is the whole
of FR-003's persistence.

## What is deliberately not modelled

**No view model.** The browser is served the analysis document as published, not a shape convenient
for rendering. Research R7 has the argument: there is one description of an analysis, it has a
schema, and a test evaluates real output against it. A second shape would be a second thing to keep
in step, and it could diverge while every existing test still passed.

**No UI state table.** Which sections a developer expanded, which project they were looking at last
week, window size, scroll position — none of it is stored. Principle IX, and none of it is missed.
`last_used_at` is the one exception that proves the rule: it is not interface state but the answer to
"which project", which FR-003 requires to survive the process.

**No new case status.** Marking a case solved from the interface is Week 4. The status column
already exists and the interface reads it; nothing this week writes it.
