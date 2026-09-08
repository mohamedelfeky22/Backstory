# Data Model: The Analysis View

**Date**: 2026-09-08 | **Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

**This feature adds no persistent entity and changes no table.** That is the headline, and it is
worth stating plainly because a screen usually brings storage with it and this one does not.

Everything the interface shows already exists: the analysis document of features 001 and 002, and
the `projects` and `cases` tables of Build Spec Section 10, written since Week 2.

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

## What is new, and lives only in memory

Three things exist for one run of the application and are never written down.

**Session** — one run of the host. Holds the port it bound, the session token, and the instant of
the last heartbeat. Dies with the process. The token in particular is never written to disk, never
logged, and not recoverable after exit; a token that outlived its session would be a credential
lying around.

**CurrentProject** — which project the interface is pointed at. Persisted only in the sense that the
`projects` table already records `last_used_at`, which is what "reopen on the last project" reads.

**PendingAnalysis** — at most one, superseded by a newer paste (FR-010). Not a queue: the developer
who pastes twice wants the second answer, and a queue would make them wait for the first.

## One query added to `Backstory.Memory`

`CaseStore` gains read-only queries and no new writes:

- `ListProjects()` — projects by `last_used_at` descending, for the selector.
- `ListRecentCases(projectRoot, limit)` — cases for one project, newest first, with the occurrence
  count of their signature.
- `FindCase(projectRoot, caseId)` — one case's stored input, scoped to the project so a case from
  another project cannot be reached.

The scoping on the last of these is the same rule as `FindPrior` in Week 2, for the same reason: a
recall from somebody else's codebase would be worse than no recall at all.

## What is deliberately not modelled

**No view model.** The browser is served the analysis document as published, not a shape convenient
for rendering. Research R7 has the argument: there is one description of an analysis, it has a
schema, and a test evaluates real output against it. A second shape would be a second thing to keep
in step, and it could diverge while every existing test still passed.

**No UI state table.** Which sections a developer expanded, which project they were looking at last
week, window size, scroll position — none of it is stored. Principle IX, and none of it is missed.

**No new case status.** Marking a case solved from the interface is Week 4. The status column
already exists and the interface reads it; nothing this week writes it.
