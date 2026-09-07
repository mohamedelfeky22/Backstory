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
- **No project command execution.** Read-only Git queries and the agent subprocess only.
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

## Budgets

Analysis < 2s on a mid-size repo · cold start to interactive < 2s · idle memory < 200 MB · agent
kill < 1s · brief within token budget (default 3,000) · first run to paste area < 45s.

## Working here

Build order is Build Spec §13, one demonstrable outcome per week. **Week 3 is a hard checkpoint**:
if the analysis view is not genuinely useful before any agent is connected, stop and fix the
analysis rather than proceed to agent integration. AC-1 through AC-15 are the release gate. Test
parsing against a corpus of real stack traces, not synthetic ones.
