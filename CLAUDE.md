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
- **No writes to user source.** Only the agent edits code, under its own approval flow.
  `File.WriteAllText`, `File.Delete` and the rest of the write surface are banned outside tests.
- **No process execution.** `System.Diagnostics.Process` is banned repository-wide. Git presence
  is detected by looking for `.git` on disk, never by running `git`. The agent subprocess arrives
  in Week 4 and will be a deliberate, reviewed exception.
- **Redaction cannot be switched off.** There is no flag, env var, or build tag that disables
  secret masking. Principle VIII admits no exception, so the codebase offers no bypass to misuse.
- **No daemon.** Nothing runs when the app is closed. The CLI wrapper lives for one command.
- **No V2 shaping V1.** No daemon hooks, collector interfaces, grouping engine, ring buffer,
  adapter contracts, or MCP surface. See Build Spec §2 and §14.

All four API bans are enforced by `Microsoft.CodeAnalysis.BannedApiAnalyzers` via
`BannedSymbols.txt`, promoted to build errors. A violation fails the build, not a review.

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

Shell is the same binary serving a local HTTP server with a browser SPA. **Not Tauri** — its host
is Rust, which would mean a second language and a sidecar. Desktop app and CLI ship as **one
binary** sharing one core.

Storage is SQLite, a single inspectable file (Week 2). Git access is by reading `.git` on disk.
Three screens (Input, Analysis, Solution), dark by default, no modal dialogs in the main flow,
analysis as one scrollable page rather than tabs.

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
Backstory.Cli ──► Backstory.Analysis ──► Backstory.Resolution ──► Backstory.Domain
   delivery          orchestration            resolver                domain
                            │                      │                      ▲
                            └──► Backstory.Parsing ┴──────────────────────┘
                                    parser — pure, no I/O
```

| Layer | Project | References | Must never |
|---|---|---|---|
| **Domain** | `Backstory.Domain` | nothing | touch I/O, flags, or formatting |
| **Parser** | `Backstory.Parsing` | Domain | touch the filesystem, network, or clock |
| **Resolver** | `Backstory.Resolution` | Domain | know about CLI options or output format |
| **Orchestration** | `Backstory.Analysis` | Domain, Parsing, Resolution | contain business rules of its own |
| **Delivery** | `Backstory.Cli` | all of the above | be referenced by anything inner |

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
- **Wire values are data, not identifiers.** JSON property names and enum strings defined in
  `contracts/analysis-output.schema.json` are `snake_case` and stay that way; map them with
  `[JsonPropertyName]`. Never rename a wire value to match C# naming — the schema is a contract.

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
```
