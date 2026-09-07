# Phase 0 Research: Headless Stack Trace Resolution

**Date**: 2026-09-07 | **Plan**: [plan.md](./plan.md)

Ten questions had to be settled before design. Each is recorded as Decision / Rationale /
Alternatives considered. Two of them (R1, R2) rest on knowledge of the .NET runtime's output format
that the Week 1 corpus is expected to confirm empirically; both are marked so that a mismatch
surfaces as a failing test rather than a silent wrong answer.

---

## R1 — What exactly does a reference-language stack trace look like?

**Decision**: Parse the line grammar below, treating the English keywords as a *hint* and the
structure as the anchor.

```
<indent> at <Namespace>.<Type>.<Method>(<params>) in <path>:line <N>
<indent> at <Namespace>.<Type>.<Method>(<params>)
--- End of stack trace from previous location ---
--- End of inner exception stack trace ---
<ExceptionType>: <message>
<ExceptionType>: <message> ---> <InnerExceptionType>: <inner message>
```

A frame is recognised by: leading whitespace, an `at ` marker, a dotted symbol, an optional
parenthesised parameter list, and an optional ` in <path>:line <digits>` tail. The header line
carries the error type and message. `--->` chains an inner exception; the `--- End of ... ---`
separators delimit the segments.

**Rationale**: The location tail is the only part that matters for resolution, and it is the most
structurally distinctive thing on the line — a path ending in a source extension followed by a
`:line <digits>` suffix. Anchoring on that keeps parsing robust when the surrounding text is not
what we expect.

The specific fragility worth naming: the words `at`, `in` and `line` come from framework resource
strings, not hardcoded literals. On a localised runtime they can be translated, which would defeat
a parser that keyword-matches only. Anchoring structurally on `:line <digits>` plus a path with a
source-file extension survives that; the keywords become a fast pre-filter, not the contract.

**Alternatives considered**:
- *Keyword-only matching on `" at "` and `" in "`* — simplest, and breaks on localised runtimes and
  on any tool that reformats traces.
- *Reading PDBs directly* — far more accurate, and completely wrong for this product: it requires
  build artefacts we may not have, adds a heavyweight dependency, and V1 must work from pasted text
  alone.
- *Regex over the whole blob rather than line-by-line* — loses frame ordering, which FR-006 requires.

**Verification**: the corpus decides. If a real trace does not match this grammar, that is a
corpus-driven test failure, not a judgement call.

---

## R2 — How are compiler-generated frames turned back into readable symbols?

**Decision**: Demangle the four Roslyn-generated shapes by extracting the original identifier from
the angle-bracketed prefix.

| Shape in the trace | Meaning | Recovered symbol |
|---|---|---|
| `<MethodName>d__12.MoveNext()` | async or iterator state machine | `MethodName` |
| `<>c__DisplayClass12_0.<Caller>b__0()` | lambda inside a closure | `Caller` (lambda) |
| `<>c.<Caller>b__12_0()` | cached static lambda | `Caller` (lambda) |
| `<Caller>g__Local\|12_0()` | local function | `Caller` → `Local` |

The rule is uniform: the identifier between `<` and `>` is the method the developer actually wrote.
For local functions, the segment between `g__` and `|` is the local function's own name, and both
are retained.

**Rationale**: Without this, the most common frames in modern async .NET code render as
`MoveNext()`, which tells a developer nothing and would make the printed symbol useless even when
the file and line are correct. The mangling scheme is a stable Roslyn convention.

Note that demangling affects only the *displayed symbol*. File and line resolution is unaffected,
because the compiler still emits the original source path and line for these frames. So a
demangling miss degrades readability, never correctness — which is the right failure mode.

**Alternatives considered**:
- *Show the raw mangled name* — honest but unreadable, and it would leak into the Week 2 brief.
- *Drop compiler-generated frames entirely* — silently discards the frames most likely to be the
  actual fault site in async code.

**Verification**: corpus-driven, as R1.

---

## R3 — How are build-machine paths remapped onto the local checkout?

*This resolves the assumption the specification explicitly flagged as most worth confirming.*

**Decision**: Longest trailing-segment match against a project file index, requiring uniqueness.

1. Normalise the frame path: separators to `/`, case-folded for comparison.
2. Split into segments and take the filename.
3. Look the filename up in the index to get candidate files.
4. For each candidate, count how many trailing segments match the frame path.
5. Take the candidates with the highest count. **If exactly one, resolve to it. If two or more tie,
   the frame is unresolved with reason `ambiguous`.**

So `C:\build\agent\_work\src\Services\OrderService.cs` resolves against a local
`D:\Projects\App\src\Services\OrderService.cs` on the strength of the shared
`src/Services/OrderService.cs` tail.

**Rationale**: The absolute prefix is an artefact of whatever machine compiled the code and carries
no information about the local checkout; the trailing segments are the part that is genuinely
stable. Longest-suffix matching uses exactly the stable part and nothing else.

Refusing to pick between ties is the important half of this decision. A wrong file that looks right
is far more damaging than an honest "I could not tell" — it would send the developer, and later the
agent, to source that never ran. This is Principle VII (falsifiable output) expressed as an
algorithm, and it is why FR-013 forbids guessing.

**Alternatives considered**:
- *Filename-only matching* — trivially wrong in any solution with several `Program.cs` or
  `Startup.cs` files, which is most of them.
- *Requiring a configured prefix mapping* — accurate, but demands setup before the tool works at
  all, violating the 45-second first-run target and the "zero integration" premise of pasting.
- *Fuzzy or edit-distance matching* — non-deterministic in spirit, hard to explain to a user, and
  in direct tension with Principle I.
- *Taking the first tie-break candidate* — the tempting shortcut, and precisely the silent-wrong-
  answer failure this product exists to eliminate.

---

## R4 — How is user code distinguished from framework code?

**Decision**: A frame is user code **if and only if** its path resolved to a real file inside the
project root. Nothing else qualifies it.

For frames carrying no file information at all, a namespace prefix check (`System.`, `Microsoft.`,
`Newtonsoft.`, and similar) groups them as framework noise for display only. That heuristic may
never override a successful resolution.

**Rationale**: Build Spec Section 5.1 already defines the signal as "stack frame resolves to a file
inside the project (user code)". Resolution *is* the classifier, so making it the definition keeps
one source of truth and means the Week 2 ranking layer inherits the same answer for free. The
namespace heuristic is cosmetic, kept subordinate so a mis-guessed prefix can never suppress a
frame that genuinely resolved.

**Alternatives considered**:
- *Namespace allow/deny lists as the primary test* — needs per-project configuration and gets
  company-internal packages wrong in both directions.
- *Reading assembly metadata* — requires build artefacts; ruled out for the same reason as PDBs.

---

## R5 — How is the 2-second budget met?

**Decision**: Build one in-memory path index per run by walking the project once, skipping
directories that cannot contain original source. Key it on case-folded filename to a list of
relative paths.

Skip list: `.git`, `bin`, `obj`, `node_modules`, `packages`, `.vs`, `.idea`, `dist`, `.backstory`.

Lookup is then a hash hit on the filename plus a scan of a handful of candidates — effectively free
compared with the walk.

**Rationale**: The walk is the only part of the run that scales with repository size; parsing a
trace and reading a few dozen source lines are trivial beside it. One walk feeding a hash index
turns every frame lookup into a near-constant-time operation, so cost is bounded by the repository
rather than by the number of frames.

Skipping `bin` and `obj` is not merely an optimisation and deserves emphasis: those directories
routinely hold *copies of and generated variants of* source files. Indexing them would manufacture
ambiguous ties in R3 and cause correct frames to be reported unresolved.

**Alternatives considered**:
- *Walking lazily per frame* — repeats the expensive step for every frame.
- *Persisting the index between runs* — a cache invalidation problem, and premature while the
  budget is met comfortably without one.
- *Shelling out to `git ls-files`* — faster on huge repositories, but only works inside a working
  tree, and Backstory must handle a plain folder.

---

## R6 — How are source files with awkward encodings read?

**Decision**: Detect a byte-order mark (UTF-8, UTF-16LE, UTF-16BE) and decode accordingly. Absent a
BOM, validate as UTF-8 and use it if valid. If invalid, fall back to a byte-to-rune mapping so every
byte still renders as *something*.

**Rationale**: The failure mode that matters is a crash or a blank window when a developer most
needs to see their code. A lossy but readable render beats an error. UTF-8 and BOM-marked UTF-16
cover effectively all real-world .NET source; the fallback exists only so nothing is fatal.

**Alternatives considered**:
- *Adding `golang.org/x/text` for full transcoding* — the correct long-term answer and an
  unjustified dependency today, given zero evidence the corpus needs it. Revisit only if a real
  sample demands it.
- *Rejecting non-UTF-8 files* — turns a cosmetic problem into a failed analysis.

---

## R7 — Which secrets are masked, and how?

**Decision**: Apply a fixed pattern set before anything reaches stdout — connection strings, bearer
tokens, common API key prefixes, credentials embedded in URLs, PEM private key blocks, JWTs, and
cloud access key identifiers. Replace each with a **visible typed marker** such as
`[redacted: jwt]`, and report a total count.

**Rationale**: Principle VIII requires masking before any display, and this feature displays source
windows that can easily contain a hardcoded credential. Principle VII requires the masking to be
visible rather than silent, so the developer can see that something was withheld and judge whether
the analysis is still trustworthy — hence a typed marker and a count rather than deletion.

Week 1 ships the fixed pattern set only. The user-editable deny list stays in Week 2, as scheduled.

**Alternatives considered**:
- *Deferring all redaction to Week 2, per the build order* — rejected. The constitution governs
  where the two conflict, and this feature prints source to a terminal today.
- *Entropy-based secret detection* — high false-positive rate, and it would mask ordinary code.

---

## R8 — What input caps enforce the untrusted-content boundary?

*This closes the Principle VIII gap identified in the Constitution Check.*

**Decision**: Enforce five caps, each announced in output rather than applied silently.

| Cap | Limit | Behaviour when exceeded |
|---|---|---|
| Total input | 10 MB | Truncate, report the truncation |
| Single line | 4 KB | Truncate that line, mark it |
| Frames parsed | 512 | Parse the first 512, report the remainder |
| Windows read | 25 | Read for the first 25 user frames, report the rest |
| Source file read | 5 MB | Skip the window, report the reason |

**Rationale**: Principle VIII requires per-line and per-field caps so that one crafted line cannot
dominate the output — a rule written for the Week 2 brief that applies just as well to a terminal
render. The caps also give the bounded-memory property the spec asks for in its large-input edge
case. Announcing rather than silently applying them is again Principle VII: a truncated analysis
that says it was truncated is honest; one that does not is misleading.

**Alternatives considered**:
- *No caps in Week 1 since no brief is generated* — leaves a memory-exhaustion path open and lets a
  hostile line dominate the terminal.
- *Silent truncation* — cheaper and directly contrary to falsifiable output.

---

## R9 — How is the corpus built and asserted?

**Decision**: Each corpus sample is a directory holding the raw trace, a manifest of project file
paths standing in for a real checkout, and the expected resolution confirmed by a human.

```
testdata/corpus/<sample-name>/
├── trace.txt        # verbatim captured output
├── project.txt      # newline-separated relative paths — a synthetic project
└── expected.json    # confirmed file, line, symbol, and user-code flag per frame
```

The resolver is built against an index interface satisfied both by a real filesystem walk and by a
manifest, so corpus tests exercise the real matching logic without shipping whole repositories.

**Rationale**: SC-003 demands at least 30 *real* traces at 95% accuracy, which forces the corpus to
be large enough that vendoring real repositories is impractical, and hermetic enough to run in CI.
A path manifest is the smallest thing that preserves what actually matters to resolution — the
shape of the path tree — while keeping each sample a few kilobytes.

Note this is the one place a seam is justified, and it is a test seam over the *index*, not a
`Parser` abstraction. Principle IX forbids adapter contracts across languages; it does not forbid
making the filesystem substitutable, without which SC-003 cannot be automated at all.

**Alternatives considered**:
- *Vendoring real repositories as fixtures* — hundreds of megabytes for 30 samples.
- *Generating synthetic traces* — explicitly disallowed by the spec's assumptions, and they would
  only ever confirm the parser against its own assumptions.
- *Mocking the resolver* — would test nothing that matters.

---

## R10 — What is the output contract?

**Decision**: Human-readable text on stdout by default; `--json` switches to a machine-readable
document. Diagnostics go to stderr so stdout stays pipeable. Exit codes: `0` at least one frame
resolved, `1` nothing resolved, `2` usage or I/O error.

**Rationale**: FR-020 needs a machine-readable mode so SC-003 can be asserted by a test rather than
a human, and FR-021 needs a non-zero exit when nothing resolves. Keeping diagnostics off stdout is
what lets the corpus runner consume output directly. Distinguishing exit `1` (worked, found
nothing) from exit `2` (could not run) matters for the Week 4 CLI wrapper, which decides whether to
open a case based on the outcome.

**Alternatives considered**:
- *JSON only, formatted by a separate tool* — the Week 1 demo is a human reading terminal output.
- *A single non-zero exit code* — conflates "no suspects" with "broken invocation", and the wrapper
  needs to tell them apart.

---

## Resolved unknowns

Every NEEDS CLARIFICATION from Technical Context is now closed. No open questions block Phase 1.

The specification's flagged assumption — build-path remapping — is resolved in R3, with the
uniqueness requirement added as the safeguard against confidently wrong resolution.
