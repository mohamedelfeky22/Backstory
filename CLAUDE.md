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
- **No network requests.** Ever. The only permitted process spawn is the configured local agent.
  Verifiable by packet capture (AC-14).
- **No writes to user source.** Only the agent edits code, under its own approval flow.
- **No project command execution.** Read-only Git queries and the agent subprocess only — and
  neither exists yet. **In V1 Week 1, `os/exec` must not be imported anywhere.** Git presence is
  detected by looking for `.git` on disk, never by running `git`. Enforced by `depguard`.
- **Redaction cannot be switched off.** There is no flag, env var, or build tag that disables
  secret masking. Principle VIII admits no exception, so the codebase offers no bypass to misuse.
- **No daemon.** Nothing runs when the app is closed. The CLI wrapper lives for one command.
- **No V2 shaping V1.** No daemon hooks, collector interfaces, grouping engine, ring buffer,
  adapter contracts, or MCP surface. See Build Spec §2 and §14.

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

Two languages, easily confused — keep them straight:

- **Reference language = C# / .NET.** What Backstory *parses*. Full stack-trace parsing and frame
  resolution. Everything else falls back to the generic `path:line` parser.
- **Implementation language = Go.** What Backstory *is written in*.

Shell is a Go binary serving a local HTTP server with a browser SPA. **Not Tauri** — its host is
Rust, so a Go core would mean a sidecar and two binaries. Desktop app and CLI ship as **one
binary** sharing one core.

Storage is SQLite, a single inspectable file. Git access is shell-out to the `git` binary. Three
screens (Input, Analysis, Solution), dark by default, no modal dialogs in the main flow, analysis
as one scrollable page rather than tabs.

Repository is **closed source**, single private repo. No license or contribution scaffolding.

## Architecture

Clean Architecture, Go-flavoured. The part that binds is the **Dependency Rule: dependencies point
inward.** Inner layers know nothing about outer ones.

```
cmd/backstory ──► internal/render ──► internal/analyze ──► internal/resolve ──► internal/model
   delivery          delivery           orchestration          resolver            domain
                                              │                    │                  ▲
                                              ├──► internal/parse ─┤                  │
                                              └──► internal/capture┴──────────────────┘
                                                   parser tier — pure, no I/O
```

| Layer | Packages | May import | Must never |
|---|---|---|---|
| **Domain** | `internal/model` | nothing in this repo | touch I/O, flags, or formatting |
| **Parser** | `internal/parse/dotnet`, `internal/parse/generic`, `internal/capture` | `model` | touch the filesystem, network, or clock |
| **Resolver** | `internal/index`, `internal/resolve`, `internal/source`, `internal/project`, `internal/redact` | `model` | know about CLI flags or output format |
| **Orchestration** | `internal/analyze` | all inner layers | contain business rules of its own |
| **Delivery** | `cmd/backstory`, `internal/render` | all inner layers | be imported by anything inner |

**Why `capture` is a parser, not delivery.** Reading bytes from stdin or a file is I/O and belongs
in `cmd/`. But the input caps are a Principle VIII security control, and if they lived in `cmd/`
the desktop app would be a second entrypoint that silently bypasses them. So `cmd/` reads raw
bytes and hands them in; `capture` applies caps, strips ANSI, and classifies — all pure functions
over a byte slice, callable from any entrypoint and testable without a filesystem.

**Domain is pure.** `internal/model` holds types and invariants with zero repo-internal imports and
no I/O. Everything else depends on it; it depends on nothing.

**Parsers are pure functions.** Text in, domain out. A parser that opens a file is a bug — resolving
paths is the resolver's job. This is what makes them trivially testable from a string.

**Exit codes live only in `cmd/`.** Inner layers return errors; they never call `os.Exit`, never
print, and never decide what an error means to a user.

### Interfaces — read this before adding one

Go interfaces are declared by the **consumer**, at the point of need, and only when there is a
second implementation or a genuine test seam. Do not add an interface per boundary just because
Clean Architecture diagrams show one.

**Never create a `Parser` interface, a language registry, or a plugin table.** `analyze` dispatches
on the captured output's kind with a plain `switch` calling a concrete function. This is
constitutional — FR-018 and Principle IX — not a style preference. The abstraction gets designed
when a second reference language is added, not before.

The **one sanctioned interface** is the path-index seam, so corpus tests can substitute a manifest
for a filesystem walk. It exists because SC-003 cannot be automated without it. If you find
yourself adding a second interface, justify it against Principle IX first.

## Error handling

- **Never discard an error.** No `_ =` on a returned error. `errcheck` runs in CI and must stay clean.
- **Wrap with context**: `fmt.Errorf("read window %s: %w", path, err)`. Always `%w`, never `%v`, so
  `errors.Is` and `errors.As` keep working up the stack.
- Sentinel errors compared with `errors.Is`; typed errors extracted with `errors.As`. Never compare
  error strings.
- Error strings are lowercase with no trailing punctuation: `"index build failed"`, not
  `"Index build failed."`.
- **No panics in library code.** `panic` is for programmer error at init only. A malformed stack
  trace is expected input, not an exceptional condition — it returns an unresolved frame with a
  reason.
- **Log or return, never both.** In this codebase inner layers return; only `cmd/` reports.
- **Errors must not carry unredacted secrets.** An error surfacing a connection string defeats
  Principle VIII as thoroughly as printing one.
- A frame that cannot be resolved is **not an error** — it is a result carrying an
  `unresolved_reason`. Reserve errors for things that stop the run.

## Go style

- **Exported `PascalCase`, unexported `camelCase`.** No underscores, no Hungarian prefixes.
- **Short, consistent receivers**: `func (f *Frame)`, `func (ix *Index)`, `func (p *parser)`. One or
  two characters, the same name on every method of a type. Never `this` or `self`.
- **Acronyms keep their case**: `ID`, `URL`, `JSON`, `HTTP`. So `userID` not `userId`, `parseJSON`
  not `parseJson`.
- **Package names** are short, lowercase, singular, no underscores. Never `util`, `common`,
  `helpers`, `shared` — those are places where unrelated code goes to hide.
- **Don't stutter**: `index.New()` not `index.NewIndex()`; `model.Frame` not `model.ModelFrame`.
- Accept interfaces, return concrete types.
- `context.Context` is the first parameter where used; `error` is the last return value.
- Zero values should be useful where it costs nothing.
- **`gofmt` is non-negotiable**; `golangci-lint` must pass clean.
- Table-driven tests with named subtests, `t.Run(tc.name, ...)`. Test files sit beside the code they
  exercise.
- **Determinism is a style rule here, not just a test.** Go randomises map iteration order — sort
  every collection before rendering. See Principle I.
- **Wire values are data, not identifiers.** JSON field names and enum strings defined in
  `contracts/analysis-output.schema.json` are `snake_case` and stay that way. Go struct fields are
  `PascalCase` carrying `json:"snake_case"` tags. Never "fix" a wire value to match Go naming — the
  schema is a contract with external consumers, and renaming breaks it silently.

## File discipline

**No monolithic files.** One concept per file, and the filename names that concept:
`frame.go`, `demangle.go`, `remap.go` — not `parser.go` holding everything.

- Soft limit ~300 lines, hard limit ~500. Past that, split by responsibility, never by line count.
- A file whose name you cannot state in one noun is doing too much.
- No `util.go`, no `helpers.go`, no `misc.go`.
- Prefer several small packages with clear names over one large package with sections.

## Budgets

Analysis < 2s on a mid-size repo · cold start to interactive < 2s · idle memory < 200 MB · agent
kill < 1s · brief within token budget (default 3,000) · first run to paste area < 45s.

## Working here

Build order is Build Spec §13, one demonstrable outcome per week. **Week 3 is a hard checkpoint**:
if the analysis view is not genuinely useful before any agent is connected, stop and fix the
analysis rather than proceed to agent integration. AC-1 through AC-15 are the release gate. Test
parsing against a corpus of real stack traces, not synthetic ones.
