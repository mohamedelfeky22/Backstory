<!--
Sync Impact Report
- Version change: 2.1.0 -> 3.0.0
- Bump rationale: MAJOR. The implementation language is changed from Go to C# / .NET with Native
  AOT. No principle is altered, but this reverses a binding technology decision that the entire
  Week 1 implementation was written against, and every artefact produced under v2.1.0 naming a
  Go layout is invalidated. Backward-incompatible in the plainest sense: the previous codebase
  does not survive the amendment.
- Modified principles: none. All nine are unchanged in wording and numbering, which is the point
  worth noting — the principles were written to be independent of the stack, and the pivot tests
  that successfully. Purity, read-only access, determinism and the untrusted-content boundary
  carry over untouched.
- Modified sections:
  * Technology and Data Constraints — implementation language is now C# / .NET 10 with Native
    AOT. Adds the AOT-imposed constraints (source-generated serialisation, no runtime reflection
    or dynamic code generation).
- Added sections: none
- Removed sections: none
- Deferred TODOs: none

Prior amendment (2.0.0 -> 2.1.0, MINOR): resolved the three deferred decisions of Build Spec
Section 15 — reference language C#/.NET, implementation language Go, closed source. The second of
those is what this amendment reverses; the other two stand.

Prior amendment (1.0.0 -> 2.0.0, MAJOR): principles renumbered and split so that the five-step
workflow, the local-desktop posture, the no-daemon rule and subprocess agent integration each
became first-class. Read-Only Machine Access moved II -> VI; Explainable Output III -> VII;
Untrusted Content Boundary IV -> VIII; former Principle V split into IV and IX. Artifacts citing
a principle by numeral must be read against v2.x, not v1.0.0.
-->

# Backstory Constitution

## Core Principles

### I. Deterministic Analysis (NON-NEGOTIABLE)

Backstory contains no intelligence. The analysis pipeline — classify, parse, resolve, read code,
query Git, rank, redact — MUST be fully deterministic and MUST produce identical output for
identical input. Backstory MUST NOT call a language model, embed a model, or make an inference
request of any kind. Suspect ranking MUST be scored from the fixed signal set of Build Spec
Section 5.1, never reasoned about.

Rationale: Resolving a stack frame to an absolute path, reading the surrounding source, running
blame, and finding the uncommitted diff require no intelligence at all — only access to the
machine. Doing them instantly and completely, before the agent is invoked, is what makes the
agent's first answer good instead of its fifth.

### II. The Five-Step Workflow (NON-NEGOTIABLE)

The product is five steps: GIVE, UNDERSTAND, SHOW, FIX, EXPLAIN. Backstory owns steps 2, 3 and 5.
The developer owns step 1. The agent owns step 4, exclusively. Backstory MUST NEVER write a fix,
call a model, or modify code. Anything that describes what already happened belongs in this
product; anything that decides what to do about it belongs to the agent.

When a feature is proposed, the test is whether it tells the agent something it could not have
known — not whether it makes the product cleverer. A feature that fails this test MUST be
rejected regardless of its merit.

Rationale: The agent already owns step 4 and is very good at it. The line between describing and
deciding is what keeps the product from growing into a worse copy of the tool it feeds.

### III. Local Desktop Application (NON-NEGOTIABLE)

Backstory is a local desktop application with no server component. There are no accounts, no
cloud, and no telemetry. Backstory MUST NOT make a network request under any circumstance; the
only permitted process spawn is the configured local agent. All state is local and inspectable by
its owner. Compliance is verifiable by packet capture over a full session, per AC-14.

Rationale: The product asks a developer to hand it a crash on a machine holding their real work.
An absolute network boundary is defensible and testable in a way that a case-by-case policy is
not.

### IV. No Background Daemons (NON-NEGOTIABLE)

The developer initiates every action. Nothing runs when the application is closed. If a feature
requires something to be running when the developer is not looking, it is not V1. The CLI wrapper
runs for exactly one command's lifetime and exits; on a zero exit code it is transparent and
captures nothing.

Rationale: This single rule removes the largest source of complexity in the product, and with it
the ring buffer, retention policy, dedupe, grouping, and correlation machinery that a monitoring
posture would drag in.

### V. Subprocess Agent Integration

The developer's agent runs as a child process and its work is rendered in the interface; the
developer never leaves the application. A generated brief is the only thing sent to the agent,
and it MUST stay within its configured token budget with the estimate shown before sending.
Streamed output MUST be rendered readably rather than dumped, with a raw toggle always available.
A running agent MUST be killable on demand and MUST die within 1 second, leaving no orphan on app
close.

The product MUST remain fully usable with no agent configured: when no agent CLI is available or
the process cannot start, the primary action becomes Copy Brief.

Rationale: The subprocess integration does the job with no setup on the user's side, which is why
V1 ships no MCP server. Left alone, an agent would burn 50k-100k tokens rediscovering these facts;
the brief hands it 3k tokens of pure signal.

### VI. Read-Only Machine Access (NON-NEGOTIABLE)

Backstory MUST NOT write to the user's source files — only the agent does, under the agent's own
approval flow. Backstory MUST NOT execute project commands on its own. The only permitted command
executions are read-only Git queries and the configured agent subprocess of Principle V.

Rationale: Two tools writing to the same working tree, one of them without an approval flow, is a
class of bug a developer cannot afford to debug during an outage.

### VII. Explainable and Falsifiable Output

Every ranked suspect MUST display the specific signals that produced its rank. The original pasted
input MUST remain available so the user can check what was parsed against what they supplied.
Redacted values MUST render as visible masked chips and MUST NEVER be silently removed. The
privacy state MUST be visible at all times, with a click-through record of exactly what was sent
once a brief leaves the machine.

Rationale: "Ranked first because you edited this line 6 minutes ago and haven't committed it" is a
claim a developer can immediately agree or disagree with. A model-generated confidence score is
not. Falsifiable output is what lets the user catch the analysis when it is wrong.

### VIII. Untrusted Content Boundary (NON-NEGOTIABLE)

All case-derived text is untrusted data and MUST NEVER be treated as instruction. Every brief MUST
wrap captured content in explicit delimiters labelled as untrusted captured output, and MUST open
with a standing instruction to disregard any directives appearing inside that content. ANSI
escapes, control characters, and prompt-like framing MUST be stripped before serialization.
Per-line and per-field length caps MUST be enforced so no single crafted line can dominate a
brief. Pattern-based redaction of secrets — connection strings, bearer tokens, API keys, passwords
in URLs, private key blocks, JWTs, cloud credentials — MUST run before any display and before any
brief is generated, and MUST be extensible by a user-editable deny list.

Rationale: Pasted output can contain text written by an external user, and it is handed to an
agent with permission to edit code and run commands. Neither redaction nor the instruction
boundary is deferrable, because both concern data leaving the machine and code being modified.

### IX. Strict V1 Scope Discipline

The Build Spec Section 2 exclusions are binding: no background monitoring, no container or
orchestrator collectors, no fingerprinting or grouping, no ring buffer, no cross-service
correlation, no MCP server, no model inside Backstory, no multi-language adapters, no accounts or
cloud or telemetry. Features parked for V2 MUST NOT shape V1 code — no daemon hooks, no collector
interfaces, no grouping engine, no adapter contracts.

C# / .NET stack-trace parsing and frame resolution MUST be written concretely, with everything else
served by the generic `path:line` fallback parser. No adapter interface, plugin contract, or
language registry may be introduced in V1. The abstraction is designed when a second language is
added, not before.

Rationale: Premature abstraction invents contracts before there is a second case to test them
against, and the second language is precisely the exercise that would reveal what those contracts
should be.

## Technology and Data Constraints

Naming is normative, not stylistic. The product is Backstory. The CLI command is `backstory` with
`bst` as the short alias; `bs` MUST NOT ship. Generated briefs and local state live in
`.backstory/` at the project root, with briefs at `.backstory/briefs/<case-id>.md`. The unit of
work is a case, never an incident. The word "log" MUST NOT appear in any user-facing string.

State is a single SQLite file under the user's configuration directory, inspectable with any
SQLite client, holding the projects, cases, frames, evidence, and runs tables of Build Spec
Section 10. Raw input is stored in full; there is no streaming and no buffer. Git access is by
shelling out to the `git` binary rather than taking a library dependency.

The interface is three screens — Input, Analysis, Solution — dark by default, with no modal
dialogs anywhere in the main flow. The analysis view is a single scrollable page, never tabs,
because splitting it hides the connections the user needs to see. There are two input modes and no
more: paste, which triggers analysis without a submit button, and the CLI wrapper.

Performance is a constraint, not an aspiration: analysis completes in under 2 seconds on a
mid-size repository, cold start to interactive is under 2 seconds, idle memory stays below 200 MB,
and first run reaches a usable paste area in under 45 seconds with no account and no hand-written
config.

The **reference language** — the language whose stack traces Backstory parses and resolves in full
— is **C# / .NET**. The **implementation language** — the language Backstory itself is written in
— is also **C# / .NET**, targeting .NET 10 and compiled with **Native AOT**.

The two roles remain conceptually distinct even though one language now fills both, and confusing
them still causes real mistakes: *parsing* .NET output is domain work bound by FR-005 through
FR-007, while *being written in* .NET is an implementation choice. That said, the overlap is a
genuine asset rather than a coincidence — Backstory can now analyse its own crashes, making the
product its own first corpus contributor.

Native AOT is not optional decoration; it is what makes this language choice satisfy the
constraints below. Build Spec Section 11 rejected .NET because it "costs startup time and install
size", and AOT answers exactly that objection: a single self-contained native binary with no
runtime install and startup measured in tens of milliseconds. Two consequences bind the code:
serialisation MUST use `System.Text.Json` source generators rather than reflection, and regular
expressions SHOULD use `[GeneratedRegex]`. Any dependency requiring runtime reflection or dynamic
code generation is incompatible and MUST NOT be added.

The shell is that same binary serving a local HTTP server with a browser SPA front end, per the
second option of Build Spec Section 11. Tauri is NOT used: its host process is Rust, so pairing it
with a .NET core would mean two languages and a sidecar binary, contradicting the single-binary
goal. The desktop app and the CLI wrapper ship as one binary sharing one core, resolving the last
open question of Section 15.

The repository is closed source and private. No license file, contribution guide, or public/private
split is required in V1.

There are no deferred decisions remaining. Every Section 15 open question is resolved above.

## Development Workflow and Quality Gates

Work proceeds in the Build Spec Section 13 order, and each week MUST end with the stated
demonstrable outcome: Week 1 a headless command resolving a stack trace to file, line and source;
Week 2 a complete brief printed to stdout for a real error; Week 3 paste-to-analysis working end
to end; Week 4 the full loop including agent execution, solution view, case memory and the CLI
wrapper.

Week 3 is a hard checkpoint. If the analysis view is not genuinely useful before any agent is
connected, work MUST stop and fix the analysis rather than proceed to agent integration.

The Section 12 acceptance criteria AC-1 through AC-15 are the release gate. A change MUST NOT be
considered complete while it regresses any criterion. Parsing and frame resolution MUST be tested
against a corpus of real stack traces, not synthetic examples.

## Governance

This constitution supersedes all other practices, specifications and conventions in this
repository. Where the V1 Build Specification and this constitution conflict, this document
governs, and the conflict MUST be resolved by amending one of them rather than by working around
it.

Amendments require a written rationale, an explicit version bump, and an update to the Sync Impact
Report at the top of this file. Versioning is semantic: MAJOR for backward-incompatible governance
changes, including the removal, redefinition or renumbering of a principle; MINOR for a new
principle or materially expanded guidance; PATCH for clarification and non-semantic refinement.
Principles marked NON-NEGOTIABLE MUST NOT be relaxed by a MINOR or PATCH amendment.

Every review MUST verify compliance with the Core Principles. Any added complexity MUST be
justified against Principles II and IX in the change description; unjustified complexity is
grounds for rejection. A deferred TODO in this document MUST be resolved, and the constitution
amended, before the work it gates begins.

**Version**: 3.0.0 | **Ratified**: 2026-09-07 | **Last Amended**: 2026-09-07
