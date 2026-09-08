# Implementation Plan: Git Evidence, Suspect Ranking, and the Brief

**Branch**: `002-git-ranking-brief` (feature directory; git branch is currently `main`) | **Date**: 2026-09-08 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/002-git-ranking-brief/spec.md`

## Summary

Week 1 answered "where did this fail". Week 2 answers "what changed, which one matters, and what
should the agent be told". Four pieces: read-only Git queries that attribute the failing line and
capture recent and uncommitted change; a scorer that ranks suspects from the fixed Section 5.1
signal set and shows its working; a single-file case store so a repeated error is recognised; and a
Markdown brief that packages the lot inside an untrusted-content boundary and a token budget.

The technical centre of gravity is not the ranking, which is arithmetic over named signals. It is
**the Git boundary**: a subprocess that must be read-only, bounded, deterministic given a clock, and
incapable of touching the repository it reads. Everything downstream is composition.

## Technical Context

**Language/Version**: C# / .NET 10, Native AOT (unchanged)

**Primary Dependencies**: `Microsoft.Data.Sqlite` — the first runtime dependency in the project.
Verified AOT-compatible by spike before planning: a 2.5 MB native binary created a table, inserted,
and read back, with zero IL warnings. Git is invoked as a subprocess, not through a library, per
Build Spec Section 11 — and a native Git library would be an AOT liability besides.

**Storage**: One SQLite file in the user's configuration directory, holding the Section 10 model.
Briefs are Markdown files under `.backstory/briefs/`.

**Testing**: `dotnet test`. Git-facing tests build real throwaway repositories in temp directories
and run real Git against them; a fake would test the fake.

**Target Platform**: Windows, macOS, Linux. Git's output format is stable across them; its path
separators are not.

**Project Type**: CLI, growing toward the desktop app of Week 3.

**Performance Goals**: Analysis including Git evidence under 2 seconds on a mid-size repository
(SC-012). Week 1 used 694 ms of that budget, and the index walk dominated. Git queries are now the
new variable and must be bounded rather than trusted.

**Constraints**: No network. No repository mutation. No writes outside `.backstory/` and the store.
Deterministic given inputs, where the clock is an input.

**Scale/Scope**: Repositories with long histories and large working diffs. The bound matters more
than completeness.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

Evaluated against constitution v3.0.0.

| # | Principle | Gate | How this feature satisfies it |
|---|---|---|---|
| I | Deterministic Analysis | **PASS — with a resolved tension** | Ranking is arithmetic over named signals; no model, no inference. But two signals are time-relative, so the analysis cannot be a pure function of project and trace. Resolved by making the clock an explicit input: `Now` is read once in the delivery layer and passed down, so the same trace, project and instant produce byte-identical output (SC-013). `DateTime.Now`/`UtcNow` stay banned everywhere except the one place that reads them. |
| II | The Five-Step Workflow | **PASS** | This is step 2 (UNDERSTAND) completed and step 3 (SHOW) extended. The brief is what step 4 consumes; nothing here writes a fix or invokes an agent. |
| III | Local Desktop Application | **PASS** | FR-037 forbids network requests; the ban list keeps the APIs unreachable. SQLite is a local file. |
| IV | No Background Daemons | **PASS** | One command, one lifetime. The store is opened and closed within it. |
| V | Subprocess Agent Integration | **N/A** | No agent until Week 4. The brief is produced and printed; nothing sends it. |
| VI | Read-Only Machine Access | **PASS — requires narrowing two Week 1 bans** | The principle permits read-only Git queries by name, and forbids writing to *the user's source files*. Week 1 banned all process execution and most file writes because nothing then needed either; those were Week 1 scoping decisions, recorded as such. This feature narrows them rather than amending the constitution. See Ban Narrowing below. |
| VII | Explainable and Falsifiable Output | **PASS** | FR-011 requires every suspect to show the signals that produced its score, and FR-013 forbids any score that is not the sum of named signals. "Ranked first because you edited this line six minutes ago and haven't committed it" is the output this principle was written for. FR-026 requires the brief to say what was dropped to fit the budget. |
| VIII | Untrusted Content Boundary | **PASS** | FR-027 and FR-028 add the delimiters and standing preamble that Week 1 could not, having produced no brief. FR-030 and FR-031 carry the caps and control-character stripping into the brief. FR-034 adds the user-editable deny list deferred from Week 1. |
| IX | Strict V1 Scope Discipline | **PASS** | No daemon, no monitoring, no grouping engine, no MCP surface. Case memory is a signature hash and a lookup, exactly as Section 9 specifies, with no clustering. No new interfaces: the codebase still has none of its own and the design keeps it that way. |

**Result: gate passes.** No principle is amended. Two Week 1 bans are narrowed, and because both were
tighter than the constitution requires, narrowing them moves *toward* the constitution rather than
away from it.

### Ban Narrowing

`BannedSymbols.txt` currently forbids process execution, most file writes, and the clock outright.
Each was correct for Week 1 and is now too tight. Each is narrowed by scope rather than removed, so
that the guarantee still fails the build everywhere it should.

| Ban | Week 1 | Week 2 | Why the narrowing is safe |
|---|---|---|---|
| `System.Diagnostics.Process` | banned everywhere | permitted **only** in `Backstory.Git`, still banned in all eight other projects | Principle VI permits read-only Git queries by name. Confining the capability to one small project means a reviewer checking "can this program run anything" reads one file, not nine. |
| `File.WriteAllText` and friends | banned everywhere | permitted **only** in `Backstory.Memory` and `Backstory.Cli` | Principle VI forbids writing to *the user's source files*. Neither the store nor `.backstory/briefs/` is source. A path guard enforces the distinction at runtime, because a compile-time ban cannot tell one directory from another. |
| `DateTime.Now` / `UtcNow` | banned everywhere | permitted **only** in `Backstory.Cli` | Determinism is preserved by making the reading an input. The analysis never reads a clock; it is told what time it is. |

The narrowing is itself testable, and is treated as a deliverable rather than a configuration change:
a test asserts that `Process` appears in exactly one project and that the ban list still covers the
rest.

## Project Structure

### Documentation (this feature)

```text
specs/002-git-ranking-brief/
├── plan.md              # This file
├── research.md          # Phase 0 output
├── data-model.md        # Phase 1 output
├── quickstart.md        # Phase 1 output
├── contracts/           # Phase 1 output
│   ├── cli.md
│   ├── brief-format.md
│   └── store-schema.sql
├── checklists/
│   └── requirements.md
├── spec.md
└── tasks.md             # Phase 2 output (/speckit-tasks — NOT created here)
```

### Source Code (repository root)

Four new projects. Existing projects are unchanged except `Analysis`, which composes the new stages,
and `Cli`, which reads the clock and writes the brief.

```text
src/
├── Backstory.Domain/        # unchanged tier: types and invariants, references nothing
│   └── (+ GitEvidence, Signal, Suspect, ErrorSignature, CaseRecord, Brief types)
│
├── Backstory.Parsing/       # unchanged
│
├── Backstory.Ranking/       # NEW. Pure: scores suspects from signals. References Domain only.
│                            #      No I/O, no clock — it is told the time.
│
├── Backstory.Brief/         # NEW. Pure: composes a Markdown document and returns a string.
│                            #      Writing it to disk is someone else's job, which is what
│                            #      makes the untrusted-boundary rules unit-testable.
│
├── Backstory.Git/           # NEW. I/O: the ONLY project permitted to start a process.
│                            #      Read-only Git queries, argument-allowlisted, bounded.
│
├── Backstory.Memory/        # NEW. I/O: the SQLite case store and the signature index.
│
├── Backstory.Resolution/    # unchanged
├── Backstory.Analysis/      # composes the new stages into the pipeline
└── Backstory.Cli/           # reads the clock, writes the brief, renders
```

**Structure Decision**: The tiers are unchanged and the Dependency Rule still points inward:
`Domain` ← {`Parsing`, `Ranking`, `Brief`} ← {`Resolution`, `Git`, `Memory`} ← `Analysis` ← `Cli`.
The compiler enforces it through the `ProjectReference` graph exactly as before.

Two placements are deliberate and worth stating. **`Ranking` and `Brief` are pure** — they reference
`Domain` and nothing else, take the time as a parameter, and return values rather than writing them.
That is what lets the untrusted-content boundary and the budget-reduction policy be tested from a
string, with no repository and no filesystem. **`Git` is its own project rather than a folder inside
`Resolution`** so that the process-execution capability has a project boundary around it: the ban
list can permit `Process` in exactly one place, and a reviewer asking "what can this program
execute?" has one small answer.

## Constitution Re-Check (post-design)

*Re-evaluated after Phase 1. Artefacts: research.md, data-model.md, contracts/, quickstart.md.*

**Result: gate still passes.** Nothing in the design weakened a principle, and three were
strengthened by being made structural rather than aspirational:

- **Principle VI is now enforced by the environment, not by intention.** R3 sets
  `GIT_OPTIONAL_LOCKS=0`, which stops Git taking the index lock to refresh it opportunistically —
  the one way a read command genuinely writes to a repository. Without that variable a "read-only"
  tool would have been quietly modifying the thing it promised not to touch. Hooks are disabled for
  the same class of reason: a repository can carry hooks that run on read commands, so "we only run
  read commands" would not have meant "we run no arbitrary code".
- **Principle VII is structural in the model.** `Suspect.score` must equal the sum of its signals'
  weights, checked as an invariant. A score exceeding its stated reasons is a confidence value in
  disguise, and the type system now refuses to carry one.
- **Principle VIII survives a hostile fence.** The brief's delimiters lengthen when captured content
  contains them (R8). A fixed delimiter is defeated by anyone who has read the format, and the
  failure would be silent: attacker text sitting outside the boundary, looking like instructions.

Three design decisions deserve a reviewer's scrutiny, recorded rather than buried:

1. **`Process` is permitted in exactly one project.** The ban narrows rather than lifts, and
   quickstart Scenario 11 asserts it stays narrow. If a second project ever needs it, that is a
   conversation and not a configuration change.
2. **The clock enters at the delivery layer and is passed down.** Nothing inner reads a clock, which
   is what keeps SC-013 testable. It also means every time-relative phrase in the output is derived
   from one instant rather than several, so a slow run cannot produce internally inconsistent
   timings.
3. **Store failure degrades rather than fails.** A locked or corrupt store costs case memory and
   nothing else. A developer running this while something is already broken should not be told the
   database is unavailable instead of being told where their exception came from.

## Complexity Tracking

> No Constitution Check violations, before or after design. Table intentionally empty.

Four new projects is more than a folder each, and the alternative was considered: adding `Git`,
`Ranking`, `Brief` and `Memory` as folders inside `Resolution` and `Analysis`. It was rejected
because the process-execution ban needs a project boundary to attach to — a folder cannot be
permitted `Process` while its siblings are denied it — and because `Ranking` and `Brief` are pure
while `Resolution` is not, so folding them together would lose the property that makes them easy to
test. CLAUDE.md's file discipline prefers several small projects with clear names for exactly this
reason.
