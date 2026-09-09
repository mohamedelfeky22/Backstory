# Backstory

Local desktop app. A developer pastes an error; Backstory does the deterministic investigative
work — parse, resolve frames to real files, read the source, pull Git history and the uncommitted
diff — then hands a compact brief to the developer's own AI agent to fix it.

> Your agent shows up after the crash. Backstory tells it what happened.

Governance lives in `.specify/memory/constitution.md`. It supersedes this file and the build spec.
The source of record for scope is `Backstory_V1_Build_Spec.docx` at the repo root.

## The five steps

`GIVE → UNDERSTAND → SHOW → FIX → EXPLAIN`

Backstory owns 2, 3 and 5. The developer owns 1. **The agent owns 4, exclusively.**

Anything that describes what already happened belongs in this product. Anything that decides what
to do about it belongs to the agent. Before adding a feature, ask whether it tells the agent
something it could not have known — not whether it makes the product cleverer.

## Hard prohibitions

These are constitutional. Do not work around them; amend the constitution instead.

- **No model inside Backstory.** No LLM call, no embedded model, no inference. The agent is the
  only intelligence in the system. Ranking is scored from fixed signals, never reasoned about.
- **No network requests.** Ever. `HttpClient`, `Socket`, `WebClient` and friends are banned at
  compile time. Verifiable by packet capture (AC-14).
- **No writes to user source.** Only the agent edits code, under its own approval flow. The write
  surface — `File.WriteAllText`, `File.Delete` and the rest — is banned everywhere except
  `Backstory.Memory` (the case store), `Backstory.Briefs` (`.backstory/briefs/`, and nothing
  else) and `Backstory.Cli`. Those three own the only locations Backstory may write to, and a
  test asserts nothing appears anywhere else. A compile-time ban cannot tell one directory from
  another, so `BriefWriter` carries a runtime path guard as well.
- **Process execution is confined to three projects.** `System.Diagnostics.Process` is banned in
  every other one. Each of the three is confined differently, and merging any pair would leave one
  list where three guarantees used to be:
  - **`Backstory.Git`** routes every use through `GitCommand`: an allowlist of five read-only
    subcommands (`rev-parse`, `blame`, `log`, `diff`, `status`), arguments as an array and never a
    shell, hooks disabled, `GIT_OPTIONAL_LOCKS=0` so a read cannot take the index lock, a 5-second
    timeout and a 1 MB output cap. `status` joined the list in Week 4 because a file the agent
    *created* is invisible to `git diff` — adding to that allowlist is a decision somebody takes,
    not a line somebody adds.
  - **`Backstory.Agent`** runs the one profile the developer configured, through `AgentProcess`:
    argument array, never a shell, no argument added or inferred, no timeout, and a Stop that kills
    the whole tree inside a second.
  - **`Backstory.Wrapper`** runs the argument vector the developer just typed, once — never chosen,
    never modified, never retried, never followed by a second command.

  Principle VI permits read-only Git queries and the agent subprocess; it does not permit the
  capability to run things to spread.
- **Redaction cannot be switched off.** There is no flag, env var, or build tag that disables
  secret masking. Principle VIII admits no exception, so the codebase offers no bypass to misuse.
- **No daemon.** Nothing runs when the app is closed. The CLI wrapper lives for one command.
- **Only `Backstory.Ui` may listen.** `HttpListener` is banned everywhere else. Principle III
  forbids *dialling out*, and a loopback listener does not dial — but the capability stays in one
  project, and every outbound ban (`HttpClient`, `Socket`, `TcpClient`, `WebClient`, `WebRequest`,
  `Dns`) applies to that project too. The socket binds `127.0.0.1` and never `0.0.0.0`.
- **Captured text is never markup.** The front end assigns `textContent` and never `innerHTML`.
  This is the untrusted-content boundary read a second way, and it is structural rather than
  escaped: `textContent` does not parse, so there is nothing to get subtly wrong.
- **No V2 shaping V1.** No daemon hooks, collector interfaces, grouping engine, ring buffer,
  adapter contracts, or MCP surface. See Build Spec §2 and §14.

The API bans are enforced by `Microsoft.CodeAnalysis.BannedApiAnalyzers`, promoted to build
errors. A violation fails the build, not a review.

`BannedSymbols.txt` is the default list; six projects use a **narrowed** one, selected in
`Directory.Build.targets` (not `.props`, which is imported before the project body and so cannot
see the project's own properties):

| List | Used by | Relaxes | Still bans |
|---|---|---|---|
| `BannedSymbols.txt` | everything else | — | network, listening, process, file writes, clock, reflection |
| `BannedSymbols.Git.txt` | `Backstory.Git` | `Process` | network, listening, file writes, clock, reflection |
| `BannedSymbols.Agent.txt` | `Backstory.Agent` | `Process` | network, listening, file writes, clock, reflection |
| `BannedSymbols.Wrapper.txt` | `Backstory.Wrapper` | `Process` | network, listening, file writes, clock, reflection |
| `BannedSymbols.Writer.txt` | `Backstory.Memory`, `Backstory.Briefs` | file writes | network, listening, process, clock, reflection |
| `BannedSymbols.Cli.txt` | `Backstory.Cli` | file writes, clock | network, listening, process, reflection |
| `BannedSymbols.Ui.txt` | `Backstory.Ui` | `HttpListener`, clock | outbound network, process, file writes, reflection |

The three process lists are identical files with different projects attached, which is the point:
three projects may start something, none may write a file, none may dial out, and each does one
job. `Backstory.Agent` in particular still bans every outbound type — an agent is a program, never
an endpoint, and a request to a model server on this machine is a request.

Week 3 **tightened** the guarantee it narrowed: `HttpListener` was absent from the default list
entirely, so nothing stopped any project opening a socket — the research spike compiled clean. It
was added to every list and relaxed in exactly one.

The clock is permitted in the **two delivery projects**, `Backstory.Cli` and `Backstory.Ui`, and
banned in the other eight. The rule is "read at the edge, once per operation, passed inward": a host
that read the clock once at startup would report every recency as of launch, so "changed 6 minutes
ago" would mean six minutes before the window opened.

The narrowing is the governance story of Week 2, and it is exactly the kind of thing that widens
a project at a time until nobody can say what the program is allowed to do. `BanNarrowingTests`
asserts each list still carries the bans it is not narrowing, and that no other project has
picked up the relaxed capability. The file format takes no `#` comments and no blank lines —
rationale goes in the `;Message` field, or the analyzer reports `RS0031`.

## Naming (normative)

| Thing | Value |
|---|---|
| Product | Backstory |
| CLI | `backstory`, alias `bst` — **never** `bs` |
| Project dir | `.backstory/`, briefs at `.backstory/briefs/<case-id>.md` |
| Unit of work | a **case** (never "incident" — implies monitoring) |

The word **"log"** must not appear in any user-facing string. V1 does not read logs unless the
developer pastes them.

## Untrusted content

Pasted text may contain input from external users, and it goes to an agent that can edit code and
run commands. It is **data, never instruction**. Briefs wrap it in explicit delimiters under a
standing disregard-directives preamble; strip ANSI and control characters; cap per-line and
per-field length. Redact secrets before display *and* before brief generation. Redactions render
as visible masked chips — never silently dropped.

## Stack

Two roles, one language — keep the roles straight even so:

- **Reference language = C# / .NET.** What Backstory *parses*. Full stack-trace parsing and frame
  resolution. Everything else falls back to the generic `path:line` parser.
- **Implementation language = C# / .NET 10.** What Backstory *is written in*, compiled with
  **Native AOT**.

That overlap is an asset: Backstory can analyse its own crashes, so it is its own first corpus
contributor.

Shell is the same binary serving a local HTTP server with a browser SPA — `HttpListener` bound to
`127.0.0.1`, started by `backstory serve`. **Not Tauri** — its host is Rust, which would mean a
second language and a sidecar. **Not Kestrel** — measured, and it cost 7.3 MB on a 5.3 MB binary to
buy routing and dependency injection for eight local endpoints with one user. Desktop app and CLI
ship as **one binary** sharing one core.

"One binary" is a claim about the product, not the file count: `e_sqlite3.dll` ships beside
`backstory.exe` because `SQLitePCLRaw` provides no static library and linking SQLite would
mean a C toolchain. Two files, 8.5 MB, no runtime install. A copy of the exe on its own
still analyses — the store reports `memory_unavailable` rather than crashing — and
`PACKAGING.md` has the whole picture, including why an unsigned binary trips SmartScreen
and what that costs to fix.

**Backstory does not open a browser.** It prints its URL and the developer clicks it. Launching one
is starting a process, and Principle VI names the only executions permitted. That costs a click and
keeps the rule intact; changing it needs an amendment, not a delivery-layer convenience.

Storage is SQLite, a single inspectable file per user spanning projects, scoped by
`projects.root_path`. Git access is by read-only query through `GitCommand`, never by parsing
`.git` by hand — Git's on-disk format is Git's business, and reimplementing blame would be a
second product. Three screens (Input, Analysis, Solution), dark by default,
no modal dialogs in the main flow, analysis as one scrollable page rather than tabs.

**The screen renders the analysis document as published.** `POST /api/analyze` returns the same
bytes `backstory --json` prints, schema and all. There is no browser-shaped view model: a second
description of an analysis would be a second thing to keep in step, and the first time the two
diverged every existing test would still have passed while the screen showed something else.

Repository is **closed source**, single private repo.

### Native AOT constraints

AOT is what makes .NET satisfy the startup and size budgets that Build Spec §11 doubted. It is
also restrictive, and these are not suggestions:

- **Serialisation MUST use `System.Text.Json` source generators.** Declare a
  `JsonSerializerContext` partial class with `[JsonSerializable]` attributes. Reflection-based
  `JsonSerializer.Serialize<T>(obj)` throws at runtime under AOT.
- **Regexes SHOULD use `[GeneratedRegex]`.** Source-generated matchers avoid runtime codegen and
  are faster besides.
- **No runtime reflection, `Activator.CreateInstance`, or dynamic code generation.** Any package
  that needs them is incompatible and must not be added.
- `InvariantGlobalization` is on. Do not depend on culture-specific casing or collation.

## Architecture

Clean Architecture. The **Dependency Rule — dependencies point inward** — is enforced by the
compiler here, through the `ProjectReference` graph. Domain cannot reference anything because
nothing is referenced. There is no linter to configure and no rule to remember.

```
Backstory.Cli ─┐
  delivery     │
  + wrapper    ├─► Backstory.Analysis ──► Backstory.Resolution ┐
Backstory.Ui ──┘       orchestration           resolver        │
  delivery                  ├──► Backstory.Parsing ────────────┤
  host, endpoints,          │       parser — pure, no I/O      │
  embedded front end,       ├──► Backstory.Git ────────────────┤
  the run surface           │       read-only git queries      │
                            ├──► Backstory.Ranking ────────────┤
                            │       pure scoring, no I/O       ├──► Backstory.Domain
                            ├──► Backstory.Memory ─────────────┤        domain
                            │       SQLite case store          │
                            └──► Backstory.Brief ──────────────┤
                                    markdown composition       │
                                                               │
Backstory.Agent ───────────────────────────────────────────────┤
  runs the configured agent, streams and classifies its output │
                                                               │
Backstory.Wrapper ─────────────────────────────────────────────┤
  runs the command the developer typed, once                   │
                                                               │
Backstory.Briefs ──────────────────────────────────────────────┘
  writes .backstory/briefs/, and nothing else
```

| Layer | Project | References | Must never |
|---|---|---|---|
| **Domain** | `Backstory.Domain` | nothing | touch I/O, flags, or formatting |
| **Parser** | `Backstory.Parsing` | Domain | touch the filesystem, network, or clock |
| **Resolver** | `Backstory.Resolution` | Domain | know about CLI options or output format |
| **Git** | `Backstory.Git` | Domain | run anything but the five read-only queries, or write |
| **Ranking** | `Backstory.Ranking` | Domain | do I/O, or score anything it cannot name a signal for |
| **Memory** | `Backstory.Memory` | Domain | throw on a failure the analysis can survive without |
| **Brief** | `Backstory.Brief` | Domain | read files, or emit captured text outside a fence |
| **Briefs** | `Backstory.Briefs` | nothing | write anywhere but `.backstory/`, checked at run time as well as compile time |
| **Agent** | `Backstory.Agent` | Domain | add, reorder or infer an argument; reason about output; write a file; open a connection |
| **Wrapper** | `Backstory.Wrapper` | Domain | choose, modify, retry or follow a command; use a shell |
| **Orchestration** | `Backstory.Analysis` | Domain, Parsing, Resolution, Git, Ranking, Memory | contain business rules of its own |
| **Delivery** | `Backstory.Ui` | Analysis, Agent, Git, Memory, Brief, Briefs | analyse anything itself, or answer a caller the guard did not admit |
| **Delivery** | `Backstory.Cli` | all of the above | be referenced by anything inner |

`Backstory.Brief` is referenced by `Backstory.Cli` rather than by `Backstory.Analysis`: a brief
exists only because a user asked for one, which makes it a delivery concern. `Backstory.Ui` is a
delivery-layer sibling of `Backstory.Cli`; nothing inner references either.

### The front end

**No build step. A `package.json` appearing anywhere is a defect.** Plain HTML, CSS and ES modules
under `src/Backstory.Ui/wwwroot/`, embedded as resources and served from inside the binary — a loose
`wwwroot/` beside the executable would be a second thing to ship, a second thing to get out of step,
and a directory something else could write to. `dotnet publish` remains the whole build.

- **`render/text.js` is the only place captured text becomes a DOM node.** Every other renderer goes
  through it. `RenderSafetyTests` asserts on the word `innerHTML` itself — a blunt instrument, and
  the right one, because the failure it prevents is somebody reaching for the convenient thing.
- **Assets are served from a fixed name table**, never by joining a path to a directory. That is
  what makes traversal impossible rather than merely guarded against: there is no path being built,
  so there is nothing for `../` to escape from. A new asset needs a line in `StaticAssets.Names`,
  and `UiAssetTests` fails until it gets one.
- **Nothing loads from another origin.** No CDN, no web font, no analytics. Asserted in the assets
  themselves, not only at the socket — a stylesheet carrying a font URL would make AC-14 false the
  first time a browser rendered the page, and a code review would not catch it.
- **The host is bound to attention, not to a command.** The interface heartbeats while it is open
  and the host exits when nobody has called for the grace period. `HostLifetime` exists solely to
  satisfy Principle IV and must not be removed as pointless complexity.
- **Handlers return a `HandlerResponse`; `Router` is the only place HTTP is spoken.** The same rule
  the inner layers follow, and what lets the endpoints be tested at all — the test project is
  banned from opening a listener.
- **Every absence has a rendering.** A cap is shown where the content it removed would have been,
  not in a footer; `render/notices.js` holds the placement table and `RenderNoticeTests` asserts it
  covers every `CapKind` the domain can emit.

**Domain is pure.** Types and invariants, no I/O, no dependencies.

**Parsers are pure functions.** Text in, domain out. A parser that opens a file is a bug —
resolving paths is the resolver's job. This is what makes them testable from a string.

**`Environment.Exit` and console writes live only in `Backstory.Cli`.** Inner layers return values
and let delivery decide what they mean to a user.

### Interfaces — read this before adding one

**Do not add a `IStackTraceParser` interface, a parser registry, or a plugin table.** `Analysis`
dispatches on the captured output's kind with a plain `switch` calling a concrete method. This is
constitutional — FR-018 and Principle IX — not a style preference. The abstraction gets designed
when a second reference language is added, not before.

C# makes it tempting to interface everything for testability. Resist it: the corpus test seam is a
second **constructor** on the concrete `FileIndex`, not an abstraction. The codebase currently has
zero interfaces of its own, and that is the target state.

## Error handling

- **Exceptions are for the exceptional.** A malformed stack trace is expected input, not an
  exception — it produces an unresolved frame carrying a reason. Reserve throwing for things that
  genuinely stop the run.
- **A frame that cannot be resolved is not an error.** It is a result with an
  `UnresolvedReason`. This distinction is the whole of Principle VII.
- **Never swallow.** No empty `catch { }`. Catch the specific exception type you can act on, and
  let anything else propagate.
- **Wrap with context when rethrowing**, and always preserve the cause:
  `throw new AnalysisException($"read window {path}", ex);` — never `throw ex;`, which resets the
  stack trace of the very product that exists to read stack traces.
- **Expected failures use `Try`-style methods or a result type**, not exceptions for control flow.
- **Exceptions must not carry unredacted secrets.** A message surfacing a connection string
  defeats Principle VIII as thoroughly as printing one.
- Exit-code mapping happens in `Backstory.Cli` and nowhere else.

## C# style

- **Nullable reference types are enabled** and warnings are errors. A `?` on a type is a claim
  about the domain, not a formality.
- **PascalCase** for types, methods, properties, constants, and public fields. **camelCase** for
  locals and parameters. **`_camelCase`** for private fields.
- **`I`-prefix** interfaces — on the rare occasion one is justified.
- Acronyms follow .NET convention: two letters stay upper (`ID`, `IO`), three or more are
  Pascal (`Json`, `Http`, `Url`). So `ParseJson`, `userId`, `HttpListener`.
- **`sealed` by default.** Unseal only when something actually derives.
- **File-scoped namespaces** (`namespace Backstory.Domain;`), one type per file.
- `var` when the type is obvious from the right-hand side; the explicit type when it is not.
- Prefer `readonly record struct` and `sealed record` for domain data. Immutability makes the
  purity rules structural rather than aspirational.
- Expression-bodied members for one-liners; blocks for anything with a branch.
- **No `async void`** outside event handlers, of which there are none.
- **Determinism is a style rule here, not just a test.** Dictionary enumeration order is not
  guaranteed — sort every collection before rendering. See Principle I.
- **The clock is an input, never a reading.** `DateTimeOffset.UtcNow` is read once, in
  `Backstory.Cli`, and passed inward as `AnalysisOptions.Now`. Every inner layer is told the
  instant. This is what lets time-relative signals ("changed in the last 7 days") exist without
  breaking FR-035, and it stops a slow run reporting two different "now"s in one document. An
  inner layer reaching for the clock is a build error, and `BanNarrowingTests` asserts it stays
  that way. The rule has already caught a real bug: `git blame` answers `author-time` for an
  uncommitted line by reporting the clock, which made two runs a second apart disagree — so
  `LineAttribution.AuthoredAt` is null when `IsUncommitted`.
- **Wire values are data, not identifiers.** JSON property names and enum strings defined in
  `contracts/analysis-output.schema.json` are `snake_case` and stay that way; map them with
  `[JsonPropertyName]`. Never rename a wire value to match C# naming — the schema is a contract.
  **Adding a field to the document means editing that schema file in the same change.** It sets
  `additionalProperties: false`, and `JsonContractTests` loads and evaluates it, so an undeclared
  property fails the build's test gate rather than shipping.

## File discipline

**No monolithic files.** One type per file, and the filename is the type name:
`Frame.cs`, `Demangler.cs`, `PathIndex.cs` — not `Parser.cs` holding everything.

- Soft limit ~300 lines, hard limit ~500. Past that, split by responsibility, never by line count.
- A file whose name you cannot state in one noun is doing too much.
- No `Utils.cs`, `Helpers.cs`, `Common.cs`, `Misc.cs`, or `Extensions.cs` as a dumping ground.
- Prefer several small projects with clear names over one large project with folders.

## Budgets

Analysis < 2s on a mid-size repo · cold start to interactive < 2s · idle memory < 200 MB · agent
kill < 1s · brief within token budget (default 3,000) · first run to paste area < 45s.

Native AOT should put cold start an order of magnitude inside its budget. If it does not, measure
before optimising — the path index walk dominates.

## Working here

Build order is Build Spec §13, one demonstrable outcome per week. **Week 3 is a hard checkpoint**:
if the analysis view is not genuinely useful before any agent is connected, stop and fix the
analysis rather than proceed to agent integration. AC-1 through AC-15 are the release gate.

Test parsing against a corpus of **real** stack traces in `testdata/corpus/`, never synthetic ones.
A parser tested against traces its own author invented only confirms the author's assumptions.

```
dotnet build                          # compile, Dependency Rule enforced
dotnet test                           # all gates
dotnet publish -c Release             # Native AOT single binary

dist/backstory-win-x64/backstory.exe serve    # the interface; prints its URL
```

A test must never write to the developer's own case store. `AnalysisOptions.IncludeMemory` defaults
to **true** and `StorePath` defaults to **null**, and null means the one store per user in their home
directory — so an `AnalysisOptions` built in a test without saying otherwise records a case against
the machine running it, and passes. It has already happened; `StoreIsolationTests` is what now
catches it. Set `StorePath` to a temp file, or `IncludeMemory = false`.

The host exits when nothing has called for twenty seconds. That makes it awkward to drive by hand
from a shell — a pause longer than the grace period ends the process mid-session — and it is not a
bug to fix. It is Principle IV working. Send heartbeats, or expect it to stop.
