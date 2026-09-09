# Data Model: The Agent Loop

**Date**: 2026-09-09 | **Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

**This feature fills in tables that already exist and adds one column.** Week 2 wrote the `runs`
table and `projects.agent_profile_json` into the schema against this week's need, with `-- Week 4`
against the columns nothing yet populated. That bet mostly paid: the store is shaped for this, and
what follows is largely a matter of writing to it.

The one thing Week 2 did not foresee is that a run has four endings and only one of them has an exit
code.

## What is written for the first time

| Column | Written by | Meaning |
|---|---|---|
| `projects.agent_profile_json` | choosing an agent (FR-001, FR-003) | The profile, as [contracts/agent-profile.md](./contracts/agent-profile.md) defines it |
| `runs.agent_label` | starting a run | Which agent, by the developer's own label |
| `runs.brief_text` | starting a run | The exact bytes sent — the record FR-011 requires |
| `runs.token_estimate`, `runs.redaction_count` | starting a run | What was shown before sending (FR-008) |
| `runs.started_at`, `runs.ended_at` | the delivery edge | Instants passed inward, never read by inner layers |
| `runs.exit_code` | a run that ran | Null for a run that never started |
| `runs.output_text` | a run that produced output | At most 2 MB, oldest discarded first (FR-017) — the same bytes that were held in memory, never more |
| `runs.diff_text` | a run that ended | Observed from the working tree, never composed |
| `runs.explanation_text` | a run that ended | Extracted, never summarised |
| `cases.status`, `cases.solved_at` | marking solved (FR-036) | The status column the interface has only read until now |

## The one column added

```sql
ALTER TABLE runs ADD COLUMN outcome TEXT;   -- completed | failed_to_start | failed | stopped
```

FR-022 requires the interface to distinguish four endings, and three of them have no exit code:
a command that could not start, a run killed by Stop, and a run that ended by the host exiting.
Encoding them as sentinel exit codes was the alternative, and it would make the store lie to a
developer reading it with a SQLite client — `exit_code = -1` means something specific on their
machine, and it would not be this.

Added by the same idempotent migration pattern `projects.last_used_at` used in Week 3: a lookup
against `pragma_table_info`, then an `ALTER TABLE`, so a store written in Week 2 or 3 gains the
column without losing a row. Old rows keep a null, which reads correctly as "recorded before this
was distinguished".

`specs/002-git-ranking-brief/contracts/store-schema.sql` is edited in the same change. The store's
shape is a contract and `StoreSchemaContractTests` reads it.

## Entities

### AgentProfile

Belongs to a project, lives in `projects.agent_profile_json`, and is the whole of what Backstory
knows about an agent.

| Field | Type | Notes |
|---|---|---|
| `label` | string | The developer's name for it. What the primary action says. |
| `command` | string | An executable name or absolute path. Never a shell string. |
| `args` | string[] | Passed as an array. May contain one `{brief}` or one `{brief_path}`. |
| `cwd` | string | Defaults to the project root. |
| `stdin` | bool | Whether the brief goes to standard input. **True by default**, and the only delivery that does not put the brief where the machine's process list can read it. Set false only by a profile carrying a placeholder. |

**What it deliberately has no room for**: an endpoint, a URL, an API key, a model identifier
Backstory interprets, a timeout, a retry count, or a second command. Every one of those would be the
beginning of a provider client, and R3 of the plan's Constitution Check explains why there is not
going to be one. A profile is a way to start a program.

**Validation**: `command` must be non-empty and resolvable; `args` may carry at most one placeholder;
`cwd` must exist. A profile that fails validation is refused when it is configured, with the reason
shown (FR-006) — not at the moment the developer is trying to fix a crash.

### Run

One invocation, one row in `runs`, belonging to one case.

```
        start
          │
          ▼
   ┌─────────────┐  cannot start   ┌──────────────────┐
   │  starting   ├────────────────►│ failed_to_start  │
   └──────┬──────┘                 └──────────────────┘
          │ started
          ▼
   ┌─────────────┐   Stop, or host exit    ┌─────────┐
   │   running   ├────────────────────────►│ stopped │
   └──────┬──────┘                         └─────────┘
          │ exited
          ├── exit code 0 ──────────────►  completed
          └── non-zero ─────────────────►  failed
```

The transitions are one-way and terminal states are final: a follow-up is a **new run**, not a
transition of the old one (FR-029). That keeps every run's record honest about what was sent and what
came back, which is what FR-011 and Principle VII need it for.

**At most one run per case is live at a time** (FR-021). The live one is held in memory by the
interface, not in the store — a row in a database claiming a process is running is a lie the moment
the host exits, and this host is designed to exit.

### Solution

**Derived, never stored as a separate thing.** Composed from the run and the working tree at the
moment it is asked for:

| Part | Source | Rule |
|---|---|---|
| Summary line | The case's error type, the file count, the outcome | Composed by Backstory from facts it holds. Never from the agent's prose. |
| Diff | Two working-tree snapshots, before and after (R6) | What is on disk. Never a composed patch. |
| Explanation | The trailing portion of the agent's output (R7) | Extracted, capped, quoted. Never summarised. |
| Changed files | The snapshot difference | Named as changes *during the run*, not as the agent's authorship — see R6. |

Its serialised shape is [contracts/solution.schema.json](./contracts/solution.schema.json), evaluated
by `JsonContractTests` the same way the analysis document is. It is a second document, not a second
description of the first: it carries a run, and it references its case by id rather than restating
the analysis.

### PriorOccurrence — extended

The type exists from Week 2 and already carries when the error was last seen. It gains what the agent
changed, when there is a solved run to draw it from, because FR-033 says the banner states what was
changed and FR-034 puts it in the brief.

Scoping is unchanged and is the point: a prior occurrence is found by signature **within one project**
(FR-035). A recall from another codebase would be worse than no recall.

### WrappedInvocation

**Not persisted as itself.** A wrapped command that succeeds leaves nothing at all — the store is not
even opened (FR-039). One that fails produces exactly the case an equivalent paste would have
produced, so there is no second kind of case and nothing in the schema distinguishing how text
arrived. That is deliberate: Section 4.2 calls the wrapper an input mode, and an input mode that
created a different shape of record would be a second product.

## Queries and writes added to `Backstory.Memory`

- `SaveAgentProfile(projectRoot, profile)` / `ReadAgentProfile(projectRoot)` — FR-003. Stored as JSON
  in the column Week 2 provided, serialised through the source-generated context like everything else.
- `StartRun(caseId, agentLabel, briefText, tokenEstimate, redactionCount, at)` — replaces the
  existing `RecordRun`, which recorded a send with no way to say how it ended. Returns the run id.
- `CompleteRun(runId, outcome, exitCode, outputText, diffText, explanationText, at)` — the other half.
- `MarkSolved(projectRoot, caseId, at)` — FR-036. The existing `MarkSolved` matches by signature,
  which is right for the CLI's `--mark-solved` and wrong for a person looking at one case; both stay.
- `ListRunsForCase(projectRoot, caseId)` — for the prior-resolution banner and the run record of
  FR-011, scoped to the project by the same rule as everything else.

## What is deliberately not modelled

**No conversation.** A follow-up is a new run carrying a new brief. Backstory stores no thread, no
message list, and no agent session identifier — an agent that maintains its own continuity across
invocations does so on its own terms, and one that does not is not made to look as though it did.

**No agent capability registry.** Nothing records what a configured command can do, which flags it
supports, or what it costs. Principle IX, and every field of it would be a guess about a program
Backstory is not allowed to reason about.

**No queue.** One run at a time per case, and a request to start a second is refused with a reason
rather than deferred. A queue would mean a developer walking away from a screen that was still going
to start a process, which is Principle IV wearing a different hat.

**No provider, endpoint, credential or model field.** Stated again here because a data model is where
one would first appear, and it would look reasonable.
