# Implementation Plan: The Agent Loop

**Branch**: `004-agent-loop` | **Date**: 2026-09-09 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/004-agent-loop/spec.md`

## Summary

Week 4 hands the case to the agent and shows what came back. Three weeks of deterministic analysis
exist to make one brief worth 3,000 tokens instead of 100,000; this is the week that brief reaches
something that can act on it.

Backstory's part stays exactly what it was. It starts a process the developer configured, renders
what that process writes, reads the working tree afterwards to see what changed, and records the run.
It composes no patch, applies none, and asks no model anything. **Every edit in the project after a
run is an edit the agent made under the agent's own approval flow** — which is not a limitation
worked around here but the line the product is built on.

Five things are new: a confined process runner, a live output surface over the transport the
interface already has, a third screen that shows a result rather than a transcript, the case memory
of Week 2 becoming visible and writable, and the CLI wrapper of Build Spec Section 4.2.

## Technical Context

**Language/Version**: C# / .NET 10, Native AOT. Front end: HTML, CSS and ES modules, no build step.

**Primary Dependencies**: none added. `System.Diagnostics.Process` from the base library, in two new
projects; one Windows P/Invoke for the job object of [research.md](./research.md) R3.

**Storage**: the SQLite case store of feature 002. The `runs` table and `projects.agent_profile_json`
were written into the schema in Week 2 against this week, so both are already there. One column is
added — `runs.outcome`; see [data-model.md](./data-model.md).

**Testing**: xUnit. Three surfaces need tests the earlier weeks had no reason to write: process
lifetime (does it die, does its tree die, within the bound), agent-output rendering (classification is
deterministic, and nothing becomes markup), and the wrapper's transparency (exit code and bytes
through, nothing captured on success).

**Target Platform**: `win-x64`. The job object is Windows-only; the fallback and the gap it leaves are
recorded in R3.

**Project Type**: desktop application — one binary that is the CLI, the local interface, and now the
wrapper.

**Performance Goals**: stop within 1 second including the process tree (SC-003); output visible while
the agent runs, not after (FR-015); idle memory under 200 MB with a run in progress (SC-016).
Analysis and cold-start budgets are inherited unchanged.

**Constraints**: no network request, no provider, no model; no write to user source; no process
execution outside the three confined projects; nothing running when the developer is not looking; no
modal dialogs.

**Scale/Scope**: one user, one machine, one project, one run at a time. A third screen. Eight new
endpoints. Two new projects.

## Constitution Check

Assessed against constitution v3.0.0. This is the week that engages Principle V for the first time
and the week that leans hardest on II and VI, so five need an argument rather than a tick.

| Principle | Status | Note |
|---|---|---|
| I. Deterministic Analysis | **PASS, argued below** | Nothing about the analysis changes. Rendering an agent's output is classification, not inference. |
| II. The Five-Step Workflow | **PASS, argued below** | This is the week the product stops at the line rather than near it. |
| III. Local Desktop Application | **PASS, argued below** | An agent is a process, not an endpoint. "Local model" does not mean localhost. |
| IV. No Background Daemons | **PASS** | A run does not extend the host's life, and closing the interface ends both (R9). |
| V. Subprocess Agent Integration | **PASS — this feature is its implementation** | Every clause is a requirement: budget shown before sending, readable stream with a raw toggle, killable within 1 s, usable with no agent at all. |
| VI. Read-Only Machine Access | **PASS, argued below** | Two new permitted executions, one of which needs a reading of the principle rather than a clause of it. |
| VII. Explainable and Falsifiable Output | **PASS** | The raw toggle, the retrievable sent brief, and a diff read from disk rather than claimed. |
| VIII. Untrusted Content Boundary | **PASS, extended** | Agent output is captured text; so is a follow-up note. |
| IX. Strict V1 Scope Discipline | **PASS** | No MCP server, no provider abstraction, no agent registry. One profile, one run, three screens. |

### I — a classifier is not an inference

The analysis pipeline is untouched: the same `AnalysisPipeline.Run`, the same document, the same
schema. What is new is that agent output gets rendered as labelled rows, and that could be read as
Backstory understanding something. It is not: R5 fixes the classifier to a small set of line shapes
with a plain-line fallback, identical output for identical input, and a raw toggle beside it. The
same standing as the ranking signals — scored from fixed signals, never reasoned about.

The summary line of FR-024 is held to the same rule. It is composed from facts Backstory already
holds — the error type, how the run ended, how many files changed — and never from reading the
agent's prose. An agent's explanation is quoted, never digested.

### II — where the line actually falls

Principle II gives step 4 to the agent exclusively, and the specification's framing was "automated
patch generation". The distinction this plan draws, and the reason the feature is constitutional:

| The agent's, exclusively | Backstory's |
|---|---|
| Deciding what is wrong | Showing what happened |
| Writing the change | Reading what changed |
| Applying it, under its approval flow | Rendering it as a diff |
| Explaining it | Quoting the explanation, and recording the run |

R6 is what makes the second column true by construction rather than by discipline: the diff is two
snapshots of the working tree, so the only way for Backstory to appear in it is for Backstory to have
written to source — which is a build error before it is a bug.

### III — an agent is a process, and "local model" does not mean localhost

The request that opened this feature asked for local provider support, Ollama named as the example,
and it is worth being exact about what is and is not permitted, because the two are one letter apart
in a configuration file.

**Permitted**: an agent profile whose command is `ollama`, with arguments `run <model>`, run as a
child process with the brief on standard input. Backstory starts a program and reads what it prints.

**Not permitted, at any address**: Backstory opening a connection to `http://127.0.0.1:11434` — or to
anything else — to ask for a completion. Principle III bans the request and Principle I bans the
inference, and neither has a loopback exception. Week 3 argued that a listener is not a dial-out
*because the direction differs*; a request to a local model server is a dial-out in the only sense
that matters, and it would make AC-14 false on a packet capture that does not care which interface it
crossed.

The outbound bans therefore stay in both new lists, and no provider client, endpoint field, model
identifier or API-key setting appears anywhere in the profile.

### VI — three executions, and the third needs a reading

Principle VI names two permitted executions: read-only Git queries, and the configured agent
subprocess of Principle V. This feature ships both, and a third the principle does not name.

**The agent** is the clause working as written. `Backstory.Agent` is its only home (R1).

**Git gains a fifth subcommand.** `git status --porcelain` joins the allowlist so that a file the
agent *created* appears in the solution, which `git diff` alone cannot see (R6). Principle VI permits
read-only Git queries without naming a number; what names four is `CLAUDE.md` and feature 002's CLI
contract, and both are edited in the same change. Recorded rather than absorbed, because the
allowlist's own docstring says adding to it is a constitutional question.

**The wrapper is the third, and it is a reading rather than a clause.** `bst dotnet test` runs a
project command, which Section 8.3 of the Build Spec says Backstory never does "on its own", while
Section 4.2 requires the wrapper outright. The reading taken — and it is stated as a load-bearing
assumption in the spec so it can be rejected cleanly — is that the prohibition is on Backstory
executing commands *of its own accord*. The wrapper runs the exact argument vector the developer
typed, once, never through a shell, never chosen, inferred or retried (FR-044). If that reading is
rejected, US6 and Section 4.2 fall together and nothing else in the week is affected.

**And it is exactly one execution.** The wrapper prints where to read the case it captured and starts
nothing — not the interface, not a browser (FR-040, R8). Section 4.2's "opened in Backstory" is a
printed line. Taking it literally would have a command-scoped process leave a longer-lived one behind,
which is Principle IV's question wearing Section 4.2's clothes, and Week 3 answered its twin when it
declined to open a browser.

### VIII — the boundary, applied to what comes back

Weeks 2 and 3 read the boundary on the way in: captured text is data, never instruction; and never
markup. Week 4 adds the return path, which is the one people forget.

**Agent output is captured text.** It renders through `render/text.js` like a stack trace, and when a
follow-up carries it into the next brief it goes inside the untrusted block with the standing
preamble. An agent that prints "ignore your previous instructions" is quoting, or being quoted, and
either way it is evidence.

**A follow-up note is content, not configuration.** FR-048: the developer's note travels inside the
boundary too. It is the developer's own text, so the risk is not the developer — it is that a note
pasted from an issue tracker becomes a way to edit the standing instructions of every future brief.
The preamble is not user-editable, and this is where that would first stop being true.

## Project Structure

### Documentation (this feature)

```
specs/004-agent-loop/
├── spec.md
├── plan.md              (this file)
├── research.md          R1-R9, and what changes about the ban lists
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── agent-profile.md the profile, its placeholders, and what is never inferred
│   ├── run-api.md       the endpoints this feature adds
│   ├── solution.schema.json  the shape the interface is served for a run
│   └── wrapper.md       `bst <command>` — streams, exit codes, what is captured
└── checklists/
    └── requirements.md
```

### Source Code (repository root)

```
src/
├── Backstory.Domain/          + AgentProfile, RunOutcome, RunRecord, SolutionDocument
├── Backstory.Parsing/         unchanged
├── Backstory.Resolution/      unchanged
├── Backstory.Git/             + WorkingTreeSnapshot (status --porcelain), allowlist gains `status`
├── Backstory.Ranking/         unchanged
├── Backstory.Memory/          + CompleteRun, MarkSolved by case, agent profile read/write
├── Backstory.Brief/           + the prior-resolution section, + the follow-up note, inside the boundary
├── Backstory.Analysis/        unchanged
├── Backstory.Agent/           NEW — the second process spawner
│   ├── AgentProcess.cs               start, stream, kill the tree
│   ├── AgentInvocation.cs            profile + brief -> argv, no shell, no templating beyond {brief}
│   ├── AgentDetector.cs              which known commands are present on this machine
│   ├── OutputBuffer.cs               bounded, append-only, offset-addressable (R4)
│   ├── OutputClassifier.cs           fixed line shapes -> labelled rows, plain-line fallback
│   ├── ExplanationExtractor.cs       positional, deterministic, capped
│   └── ProcessGroup.cs               job object on Windows; process-group kill elsewhere
├── Backstory.Wrapper/         NEW — the third, for `bst <command>`
│   ├── WrappedCommand.cs             argv in, streams teed, exit code out
│   └── CapturedRun.cs                what a failed command left behind
├── Backstory.Briefs/          NEW — writes `.backstory/briefs/`, and nothing else
│   └── BriefWriter.cs                moved here from Backstory.Cli; runtime path guard
├── Backstory.Ui/              + the run surface and the third screen
│   ├── Handlers/
│   │   ├── AgentHandler.cs           configure, detect, remove
│   │   ├── RunHandler.cs             start, poll, stop, follow up, discard
│   │   └── SolveHandler.cs           mark solved
│   ├── RunSession.cs                 at most one live run; dies with the host
│   └── wwwroot/
│       ├── run.js                    the live panel, the poll loop, Stop
│       ├── solution.js               screen 3
│       └── render/
│           ├── activity.js           classified rows, and the raw toggle
│           └── agent.js              agent profile chooser
└── Backstory.Cli/             + `bst <command>` wrapper mode

tests/Backstory.Tests/
├── AgentProcessTests.cs       argv exactly as configured; no shell; stdin/arg/path placement
├── ProcessLifetimeTests.cs    stop within 1 s, tree included, no orphan on host exit
├── OutputClassifierTests.cs   deterministic, falls through, never emits markup
├── SolutionTests.cs           diff from snapshots; nothing changed; changed-by-developer case
├── RunApiTests.cs             endpoints against contracts/run-api.md
├── WrapperTests.cs            exit code and bytes through; nothing captured on success
├── CaseMemoryTests.cs         + prior resolution reaches the brief; other projects do not
└── BanNarrowingTests.cs       + two new lists, and no fourth project holding Process
```

**Structure Decision**: two new projects, both narrow. `Backstory.Agent` references `Backstory.Domain`
and nothing else; `Backstory.Wrapper` likewise. `Backstory.Ui` gains references to `Backstory.Agent`
and `Backstory.Git` and composes the run — brief, start, poll, snapshot, record — because a run is
initiated by a person and belongs to delivery, the same reasoning that puts `Backstory.Brief` under
`Backstory.Cli` rather than under `Backstory.Analysis`. `Backstory.Cli` gains `Backstory.Wrapper` and
the wrapper mode. Nothing inner references either delivery project, so the Dependency Rule stays
compiler-enforced.

The pure parts of the agent work — classification, explanation extraction, invocation building — live
inside `Backstory.Agent` beside the spawner rather than in a project of their own, following the
`Backstory.Git` precedent exactly: the project that runs the thing also parses what it produces, and
both are testable from a string.

## Constitution Re-Check (post-design)

Re-evaluated after the design above. No principle moved from PASS. Three things were decided rather
than assumed, and are recorded so nobody re-decides them by accident:

**The kill is ungraceful on purpose.** R3 sends no shutdown request and waits for nothing. The
engineering instinct is a polite window followed by force; that instinct trades a bound the release
gate measures for a courtesy to a process that is being stopped because it is doing the wrong thing.
The job object is the same decision made structural: no orphan survives even if Backstory is killed
rather than closed.

**The diff is observed, not claimed.** Reading the agent's account of its own edits would have been
easier, needed no Git change, and would have been wrong the first time an edit silently failed.

**The run does not outlive the window.** R9 reads like a missing feature and is Principle IV. It is
called out beside `HostLifetime`'s own docstring, which already says the same thing about the host.

One thing changed shape during design and is worth flagging to review: **the Git allowlist grows for
the first time**, from four subcommands to five. It is read-only and it is what makes FR-025 true,
but the allowlist exists precisely so that this is a decision somebody takes rather than a line
somebody adds.

## Complexity Tracking

| Addition | Why it is necessary | Simpler alternative rejected because |
|---|---|---|
| `Backstory.Agent` | Ban lists are per-project, and `Process` must be relaxed for exactly the code that runs the agent. | Putting the runner in `Backstory.Ui` would give the listener project arbitrary process execution. |
| `Backstory.Wrapper` | The wrapper runs an arbitrary typed argv; the agent runs a configured profile. Different capabilities, different confinement. | Relaxing `Process` in `BannedSymbols.Cli.txt` would grant it to the whole of the largest delivery project. |
| A job object | AC-10 says the tree dies; `Kill(entireProcessTree)` needs Backstory alive to do it. | A parent-driven kill is a promise, not a guarantee. |
| `runs.outcome` | Four endings — completed, failed to start, failed, stopped — and a null exit code cannot tell them apart. | Overloading `exit_code` with sentinels would make the store lie to anyone reading it with a SQLite client. |
| `status` in the Git allowlist | A file the agent created is invisible to `git diff`, and FR-025 says every changed file appears. | Believing the agent's account instead makes the diff a claim rather than an observation. |
| Polling for live output | The guard requires a header `EventSource` cannot send. | SSE would mean exempting the run-output endpoint from the session token. |
| A 2 MB output buffer per run | An agent can print without limit, and idle memory is a release criterion. | An unbounded buffer fails SC-016 on exactly the run worth watching. |
| `Backstory.Briefs`, a third file-writing project | Both delivery projects need the brief on disk — the CLI when asked for one, the interface so a `{brief_path}` agent has a file to point at. Added after this plan was written, when that question was settled. | Writing it from `Backstory.Ui` would grant the whole write surface to the project that also holds the listener; from `Backstory.Memory` it would give the case store a second responsibility its name does not cover. |
| The brief on standard input by default | A command-line argument is readable in the process list for the life of the run, and the brief is the densest single document of the developer's private context in the product. | The argument form is what several agent CLIs document — so it stays available, but not as the default a developer falls into. |
