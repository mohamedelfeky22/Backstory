# Implementation Plan: The Analysis View

**Branch**: `003-analysis-view` | **Date**: 2026-09-08 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/003-analysis-view/spec.md`

## Summary

Week 3 puts a screen in front of two weeks of headless analysis. The binary gains the ability to
serve a local interface; the interface renders the analysis document it already produces.

Nothing about the analysis changes. `AnalysisPipeline.Run` is called exactly as the CLI calls it,
returns exactly the document the CLI prints, and the browser renders that document. This is the
single most important structural property of the week: there is one analysis, one schema, one set of
answers, and the screen is a second way of reading them rather than a second source of them.

Four things are new: a host that listens on loopback, a small set of endpoints, a front end of plain
HTML, CSS and ES modules served as embedded resources, and the safety work that follows from
rendering untrusted text in a browser.

## Technical Context

**Language/Version**: C# / .NET 10, Native AOT. Front end: HTML, CSS and ES modules, no build step.

**Primary Dependencies**: none added on the .NET side. `System.Net.HttpListener` from the base
library (measured against Kestrel in [research.md](./research.md) R1). One vendored front-end file:
`highlight.js`, pinned and checked in with its licence.

**Storage**: unchanged — the SQLite case store of feature 002. The `projects` table gains no columns;
"recently used projects" is a query over rows that already exist.

**Testing**: xUnit, as before. New surfaces need three kinds of test that the headless weeks did not:
host behaviour (who is allowed to talk to it), rendering safety (captured text is never markup), and
the front-end module logic that turns a document into DOM.

**Target Platform**: `win-x64` for Week 3. The host is the one component with real cross-platform
risk; see R1.

**Project Type**: desktop application — one binary that is both the CLI and the local interface.

**Performance Goals**: paste to analysis on screen under 2 s (SC-002); cold start to interactive
under 2 s (SC-011); idle memory under 200 MB (SC-012). The host measured at 124 ms to listening and
10 MB idle, so the budgets are met by the analysis, not by the shell.

**Constraints**: no network request of any kind; no process spawn beyond read-only Git; nothing
running when the developer is not looking; no modal dialogs; dark by default.

**Scale/Scope**: one user, one machine, one project at a time. Two screens. Eight endpoints.

## Constitution Check

Assessed against constitution v3.0.0. Three principles need an argument rather than a tick.

| Principle | Status | Note |
|---|---|---|
| I. Deterministic Analysis | **PASS** | The interface renders; it does not analyse. The clock stays an input, read once at the edge. |
| II. The Five-Step Workflow | **PASS** | This is step 3, SHOW. Step 4 remains the agent's, exclusively, and no part of it is built this week. |
| III. Local Desktop Application | **PASS, argued below** | A loopback listener is not an outbound request. |
| IV. No Background Daemons | **PASS, argued below** | The host outlives a command but not the developer's attention. |
| V. Subprocess Agent Integration | **N/A** | No agent this week. |
| VI. Read-Only Machine Access | **PASS, argued below** | No new process spawn — which is why no browser is launched. |
| VII. Explainable and Falsifiable Output | **PASS** | FR-021 requires every absence to state its reason on screen; SC-015 checks it. The raw text stays retrievable. |
| VIII. Untrusted Content Boundary | **PASS, extended** | The boundary gains a second meaning: captured text is not markup either. |
| IX. Strict V1 Scope Discipline | **PASS** | Two screens, no third. No agent, no settings, no dashboard. |

### III — a local server, and no network request

Principle III forbids Backstory *making* a network request, and the Technology constraints of the
same document mandate "that same binary serving a local HTTP server with a browser SPA front end".
Both hold at once because they are about different directions: the ban is on dialling out, and a
loopback listener does not dial. AC-14 remains exactly as testable as before — a packet capture over
a full session shows nothing leaving the machine, and now also shows nothing arriving from off it,
because the socket is bound to `127.0.0.1`.

The outbound bans stay in every ban list, including the new one. What changes is that
`System.Net.HttpListener` is added to the default list — it is absent today, so nothing currently
stops any project opening a listener — and permitted in exactly one, `Backstory.Ui`. Week 3 tightens
the guarantee it narrows.

### IV — a host is not a daemon

"Nothing runs when the developer is closed" is the rule, and a process that serves a screen plainly
runs for longer than one command. The distinction Principle IV draws is between running *while the
developer is using it* and running *when they are not looking*, and the CLI wrapper is described in
the same paragraph as living for one command's lifetime.

So the host is bound to attention rather than to a command: the interface sends a heartbeat while it
is open, and the host exits when no client has been present for a short grace period. Closing the
tab ends the process. There is no service, no autostart, no tray icon and nothing to stop. SC-016
asserts that closing the application leaves no process running.

### VI — why no browser is launched

Principle VI is explicit: *"The only permitted command executions are read-only Git queries and the
configured agent subprocess of Principle V."* Opening a browser is neither, so Backstory prints its
URL and the developer clicks it. This costs a click and keeps the rule intact; see R2, where the
alternative — a deliberate amendment — is recorded as a question rather than taken.

### VIII — the boundary, read twice

Week 2 read the untrusted-content boundary as *captured text is data, never instruction*, aimed at
an agent parsing Markdown. A screen adds the second reading: **captured text is also never markup**.
The rule is enforced structurally rather than by escaping — the front end assigns `textContent` and
never `innerHTML`, a test asserts `innerHTML` appears nowhere, and a Content-Security-Policy with no
inline execution catches anything that got past both. R4 has the reasoning.

## Project Structure

### Documentation (this feature)

```
specs/003-analysis-view/
├── spec.md
├── plan.md              (this file)
├── research.md          R1-R7, with the measurements behind R1
├── data-model.md
├── quickstart.md
├── contracts/
│   └── ui-api.md        the eight endpoints and their rules
└── checklists/
    └── requirements.md
```

### Source Code (repository root)

```
src/
├── Backstory.Domain/          unchanged
├── Backstory.Parsing/         unchanged
├── Backstory.Resolution/      unchanged
├── Backstory.Git/             unchanged
├── Backstory.Ranking/         unchanged
├── Backstory.Memory/          + project list queries
├── Backstory.Brief/           unchanged
├── Backstory.Analysis/        unchanged
├── Backstory.Ui/              NEW — the host, the endpoints, the embedded front end
│   ├── LocalHost.cs                  binds loopback, finds a port, runs the loop
│   ├── SessionToken.cs               per-run secret, never written to disk
│   ├── RequestGuard.cs               origin, Sec-Fetch-Site and token checks
│   ├── ResponseWriter.cs             status, headers, CSP, JSON and asset bodies
│   ├── StaticAssets.cs               embedded resource lookup and content types
│   ├── Router.cs                     path to handler, no framework
│   ├── Handlers/
│   │   ├── ProjectsHandler.cs
│   │   ├── BrowseHandler.cs          bounded directory listing for the chooser
│   │   ├── AnalyzeHandler.cs
│   │   ├── CasesHandler.cs
│   │   └── BriefHandler.cs
│   └── wwwroot/                      embedded, served as-is
│       ├── index.html
│       ├── app.css
│       ├── app.js                    screen state, fetch, keyboard
│       ├── render/
│       │   ├── analysis.js           the document to DOM
│       │   ├── suspects.js
│       │   ├── source.js             window rendering, failing-line marker
│       │   ├── diff.js               unified diff to DOM (R6)
│       │   └── text.js               the only place text becomes a node
│       ├── vendor/
│       │   ├── highlight.min.js      pinned, with LICENSE
│       │   └── highlight.css
│       └── input.js                  paste, drag, recent cases
└── Backstory.Cli/             + serve mode; still owns Main

tests/Backstory.Tests/
├── LocalHostTests.cs          binding, port selection, lifetime
├── RequestGuardTests.cs       who is refused, and why
├── UiContractTests.cs         endpoints against contracts/ui-api.md
├── RenderSafetyTests.cs       no innerHTML; captured markup stays text
└── UiAssetTests.cs            every asset embedded, CSP present, no external URL
```

**Structure Decision**: one new project, `Backstory.Ui`, referencing `Backstory.Analysis`,
`Backstory.Memory` and `Backstory.Brief`. It is a delivery-layer sibling of `Backstory.Cli` and
nothing inner references it, so the Dependency Rule holds by the same compiler-enforced graph as
before. `Backstory.Cli` keeps `Main` and gains a serve mode; the two share one core and ship as one
binary, which is the arrangement the constitution requires.

The front end lives inside `Backstory.Ui` as embedded resources rather than beside the binary. A
loose `wwwroot/` next to the executable would be a second thing to ship, a second thing to get out
of step, and a directory an attacker could write to.

## Constitution Re-Check (post-design)

Re-evaluated after the design above. No principle moved from PASS.

Two things are worth recording because they were decided rather than assumed:

**The host's lifetime is a design commitment, not a side effect.** Heartbeat-and-exit is the only
part of this feature that exists purely to satisfy a principle. Without Principle IV the obvious
implementation is a server that runs until it is killed, and that is precisely the thing the
principle forbids. It is called out here so nobody later removes it as pointless complexity.

**The interface adds no new description of an analysis.** The temptation was a view model shaped for
the browser. It was refused (R7): the document has a published schema and a test that evaluates real
output against it, and a second shape would be a second thing to keep in step — one that could
diverge while every existing test still passed.

## Complexity Tracking

| Addition | Why it is necessary | Simpler alternative rejected because |
|---|---|---|
| A new project, `Backstory.Ui` | The ban lists are per-project. Putting the listener in `Backstory.Cli` would grant that capability to the CLI as well, which has no use for it. | Fewer projects would mean a wider ban. |
| A per-session token and origin checks | Any page in the developer's browser can address a loopback port, and this one reads their source. | Loopback alone is not a boundary. |
| A heartbeat | Principle IV. | A server that runs until killed is a daemon by another name. |
| One vendored front-end file | C# is genuinely hard to tokenise well, and the demo is a screen. | A hand-rolled highlighter mis-colours raw string literals in the one screenshot that matters. |
| A directory-listing endpoint | A browser cannot hand a page an absolute path, so FR-001 needs the application to do the choosing. | A typed path is a worse first run than a chooser, and AC-1 is timed. |
