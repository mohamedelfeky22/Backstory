# Research: The Agent Loop

**Date**: 2026-09-09 | **Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

Nine decisions. Week 3's first decision was measured because it was a size trade; this week's are
argued, because almost all of them are about what Backstory is allowed to do rather than what it
costs. The one number that must be measured — the kill latency of AC-10 — is measured in the
[quickstart](./quickstart.md), not here, because it is a property of the shipped thing.

---

## R1 — Where the agent subprocess lives, and what confines it

**Decision**: a new project, `Backstory.Agent`, holding `AgentProcess` — the second place in the
codebase that may start a process. `System.Diagnostics.Process` is relaxed in
`BannedSymbols.Agent.txt` and banned everywhere else it already was.

**Rationale**: `Backstory.Git` is the precedent and the model. Principle VI permits exactly two
executions and the distance between "we only run the configured agent" and "we cannot run anything
else" is the distance between a convention and a guarantee. One project, one entry point, one
reviewable file.

But the guarantee has a different shape here, and the difference is worth stating plainly rather
than discovering later. `GitCommand` confines by **allowlist**: four subcommands, and everything else
is refused. An agent runner cannot do that — the whole point is that the developer names a command
Backstory has never heard of. So what confines this one instead:

| Property | `GitCommand` | `AgentProcess` |
|---|---|---|
| What may run | Four named subcommands | Whatever the developer configured, and only that |
| Who chose it | Backstory | The developer, explicitly, in advance |
| Shell | Never | Never |
| Arguments | Array, built by Backstory | Array, exactly as configured — never edited, extended or reordered |
| When it runs | During analysis | Only on an explicit action, one at a time per case |
| Bound | 5 s timeout, 1 MB output | No timeout; a retained-output cap, and a Stop that always works |

The last row is the real difference. A Git query that takes five seconds is broken; an agent that
takes five minutes is working. So the agent is not bounded by time — it is bounded by the developer,
which is why R3 matters as much as this decision does.

**What `AgentProcess` must not grow**: argument templating beyond substitution of the brief (R2),
retries, a fallback command, environment inference, or any notion of what the configured command
*is*. FR-005 and FR-044 say the same thing from two directions: Backstory runs what it was told to
run. A runner that "helpfully" adds `--yes` has become a thing that decides.

**Alternatives considered**: putting the runner in `Backstory.Ui`, which already has a narrowed list.
Rejected — the interface would then hold both the listener and arbitrary process execution, which is
precisely the combination the per-project lists exist to keep apart.

---

## R2 — How the brief reaches the agent

**Decision**: standard input by default; two placements a profile may choose instead, and no others.

| Form | Written as | For |
|---|---|---|
| **Standard input** | **the default; no placeholder** | **Everything, unless a profile says otherwise** |
| An argument | `{brief}` in the argument array | Agents taking a prompt on the command line (`claude -p {brief}`) |
| A path | `{brief_path}` in the argument array | Agents that prefer to read a file |

**Why standard input is the default** (settled in clarification): a command-line argument is visible
in the machine's process list for the life of the run, readable by anything else running as the same
user. The brief is built from the developer's own source, their commit messages and their pasted
output — the one document in this product assembled specifically to be dense with their private
context. It also has no length limit on standard input, which the argument form does.

An argument-style agent stays configurable, because several document exactly that invocation. What
changes is which way a developer falls into by default.

Substitution happens on the **already-parsed argument array**, never on a command line, so a brief
containing quotes, newlines or a semicolon cannot become a second argument or a second command. This
is the same property that makes `GitCommand` safe against a hostile filename, and it matters more
here: the brief contains text a stranger may have written.

**Rationale for `{brief_path}` existing at all**: Section 6.2 already requires the brief be written
to `.backstory/briefs/<case-id>.md`, so pointing an agent at it costs nothing and avoids the one
real limit of the argument form — Windows caps a command line at 32,767 characters, and while a
3,000-token brief is roughly 12,000, a raised budget plus a long path is not comfortably clear of it.
When the argument form would exceed the cap, the run is refused with a reason naming the budget
(FR-010a), rather than being silently truncated into an unusable brief. Truncation is the worse
failure: a brief cut at an arbitrary byte still looks like a brief, and the agent would act on it.

**One environment variable, carrying a path** (settled after Week 4's US4): `BACKSTORY_BRIEF` holds
the absolute path of the written brief on every run, so an agent that prefers a file — or a wrapper
script around one — can find it without the profile being edited.

The distinction that makes this safe is the one this decision originally got wrong by stating too
broadly. An environment variable is inherited by every grandchild the agent starts, so the brief's
**text** must never go in one: that would hand a test runner and a package manager the densest
document of the developer's private context in the product. A **path** is a pointer to a file
already sitting in the project the agent is working in, readable by anything that could already read
the project. When no file could be written the variable is unset rather than empty.

**What is still never done**: no shell, no `-c`, no environment variable carrying the brief's
contents, and no writing the brief anywhere other than the location Section 6.2 fixes — enforced at
run time by `BriefWriter`'s path guard, because a compile-time ban cannot tell one directory from
another.

---

## R3 — Stopping within a second, and leaving no orphan

**Decision**: kill the tree immediately, and hold the tree in a job object so that "immediately" does
not depend on Backstory still being alive to do it.

1. **Stop** calls `Process.Kill(entireProcessTree: true)`. No graceful window.
2. **On Windows**, the child is created inside a job object with kill-on-close set, so every
   descendant dies when Backstory's handle closes — including when Backstory is killed rather than
   closed.
3. **On host exit**, the same stop runs for any live run before the process returns.

**Rationale**: AC-10 gives one second for the process *and everything it started*, and agents start
things — a language server, a test run, a package manager. A polite shutdown request is the normal
engineering instinct here and it is the wrong one: it introduces a wait whose length is decided by
the thing being stopped, and the criterion is a bound. The developer pressing Stop has already said
what they want.

The job object is the part that is easy to leave out and hard to add later. `Kill(entireProcessTree)`
walks a snapshot of children from the parent, so it needs the parent to be running and to get there
first; a job object needs neither. It is the difference between a promise kept when things go well
and a guarantee. It is one P/Invoke, AOT-compatible, and Windows-only — on other platforms the
process-group kill is the fallback, and the difference is recorded as a platform gap rather than
papered over.

**Accepted consequence**: an agent stopped mid-edit leaves whatever it had already written on disk.
That is honest — Backstory cannot undo the agent's writes without writing to source itself, which
Principle VI forbids — and US3 scenario 5 makes it something the view states rather than something
the developer discovers.

---

## R4 — How live output reaches the browser

**Decision**: incremental polling. `GET /api/run/{id}/output?from=<offset>` returns everything
appended since that offset. No server-sent events, no WebSocket.

**Rationale**: the interface already has a guard that refuses any request without the session token
in a header, and `EventSource` cannot set headers. Adopting SSE therefore means either weakening the
guard for exactly one endpoint — the one that streams a subprocess's output, which is the last one
that should be the exception — or moving the token into a URL, where it lands in histories and
referrers. A `WebSocket` upgrade over `HttpListener` avoids the header problem but adds a second
protocol, a second lifetime to manage, and a Windows-only dependency for the thing that carries the
week's headline feature.

Polling costs a request every couple of hundred milliseconds to a loopback socket for one user, which
is nothing, and it composes with what already exists: the poll *is* the heartbeat, so a browser
watching a run keeps the host alive by watching it, and a browser that closed stops both at once.
Progressive rendering — FR-015 — is satisfied by anything that delivers output while the process
runs; it does not require a push transport.

**The buffer behind the offset holds 2 MB per run** (FR-017, settled in clarification), append-only,
discarding the oldest bytes first. Roughly 20,000 lines — more than a real run produces, and small
enough that a runaway agent cannot move the number SC-016 measures. Two consequences follow. The
offset a client polls with may fall *behind* the buffer's start, so the response says how much was
dropped rather than silently resyncing; and what the case record keeps is the same 2 MB, because
writing more to the store than was ever held in memory would mean a second, unbounded copy.

The dropped region renders as a notice where the missing output was, which is the rule the analysis
view already follows for every other absence.

**Alternatives considered**: SSE (header problem above), WebSocket (protocol and platform cost),
long-poll over `HttpListener` (holds a thread per waiting client for no gain over a 200 ms poll).

---

## R5 — Rendering agent activity without understanding it

**Decision**: a fixed classifier over line shapes, and the raw stream always one toggle away.

Section 6.3 asks for "tool calls and file reads shown as compact labelled rows rather than raw text",
and the tempting reading of that is a thing that understands agent output. It must not be. The
classifier recognises a small, fixed set of shapes — a line that is a path, a line that begins with a
recognised verb, a fenced block, a diff hunk — labels them, and **falls through to a plain line for
everything it does not recognise**. It never infers meaning, never scores, never summarises, and it
is identical in behaviour for identical input. This is the same standing as the ranking signals:
deterministic classification from a fixed set, which Principle I permits, rather than reasoning about
content, which it forbids.

The raw toggle is what makes this acceptable rather than merely defensible. If the classifier gets it
wrong the developer can see exactly what the agent wrote, which is Principle VII applied to a second
kind of output: falsifiable rendering.

**ANSI handling**: stripped, using the sanitiser the capture stage already has. Agent output is
captured text and goes through the same door as everything else — colour is not carried through,
because reproducing a terminal's colours in a browser means interpreting escape sequences, and
interpreting them is what created every terminal-emulation vulnerability in the genre.

**Partial lines matter here.** Agents print spinners and progress without a trailing newline. The
reader appends bytes as they arrive rather than waiting for a line, or the panel sits blank while the
agent works — which would fail FR-015 in exactly the case a developer notices.

---

## R6 — Where the diff comes from

**Decision**: two snapshots of the working tree, taken with the read-only Git queries that already
exist — one immediately before the run starts, one when it ends. What changed between them is what
the run changed. **Backstory composes no patch and applies none.**

**Rationale**: the alternative is to believe the agent. An agent's own account of what it edited is
untrusted captured text, and it can be wrong without lying — an edit that failed, a file it meant to
touch, a change it reverted. Reading the tree makes FR-025 true by construction: the diff shown is
what is on disk. It also costs nothing new, because `WorkingChangeReader` already produces exactly
this from `git diff`.

**The gap this exposes, and the change it needs**: `git diff` does not see a file the agent *created*,
because an untracked file has nothing to diff against — and creating a file is an ordinary thing for
an agent to do. FR-025 says every changed file appears, so the snapshot must also list untracked
paths, which means **adding a fifth subcommand to the Git allowlist**:

```
rev-parse    blame    log    diff    status
```

`git status --porcelain` is read-only, and Principle VI permits "read-only Git queries" without
naming a number. What names four is `CLAUDE.md` and `specs/002-git-ranking-brief/contracts/cli.md`,
and both must be edited in the same change as the code — the allowlist's own docstring says adding to
it is a constitutional question rather than a refactor, and answering that question quietly would be
worse than the gap. The narrower alternative, `git ls-files --others --exclude-standard`, is a sixth
subcommand doing less; `status --porcelain` answers "what is different here" in one call and is the
one a reviewer can check by hand.

**Attribution, honestly bounded**: a file the *developer* edited while the agent worked also appears
between the two snapshots. Backstory cannot tell them apart and must not guess, so the view names the
window rather than claiming authorship — these are the changes in the project during the run. That is
a true statement; "the agent changed these files" would not always be.

---

## R7 — The explanation

**Decision**: extract the trailing portion of the agent's output after the last classified activity
row, capped, and render it as prose. Nothing else.

**Rationale**: Section 6.4 wants "the agent's explanation, extracted from its final output" — and
*extracted* is the operative word. Summarising it would require the intelligence Principle I forbids,
and paraphrasing it would put words in the agent's mouth on a screen whose whole argument is that the
developer can check what it says. So the rule is positional and deterministic: agents end with their
answer.

When the rule finds nothing — the output ends mid-activity, or there was no output — the view says
there is no explanation rather than presenting the last few lines of a build log as one. The one-line
summary of FR-024 is composed the same way: from facts Backstory already holds (the error type, the
count of files changed, how the run ended), never from the agent's prose.

**The extracted text is still untrusted.** It renders through `render/text.js` like everything else,
and if it reaches a later brief it goes inside the boundary. An agent's output is not more
trustworthy than a stack trace; it is text that arrived from a program.

---

## R8 — The CLI wrapper

**Decision**: a third confined process exception, in its own project, `Backstory.Wrapper`. Standard
input is inherited; standard output and error are piped through to the developer's terminal and teed
into a buffer; the child's exit code becomes the wrapper's exit code.

**Rationale for a separate project**: the capability is different from the agent's. `AgentProcess`
runs a command the developer configured once, deliberately, for this project; the wrapper runs
whatever argument vector was typed at the prompt. Both are legitimate and neither should be able to
reach the other's job. Keeping them apart also keeps `BannedSymbols.Cli.txt` free of `Process` — the
CLI project is the largest of the delivery projects and the one most likely to grow a convenience.

**Rationale for pipes rather than a pseudo-terminal**: capture requires the streams, and there is no
way to read what a child writes to an inherited handle. The cost is real and must be stated rather
than discovered: a program that checks whether its output is a terminal will turn colour off, drop
its progress bar, and sometimes change its output format entirely. `dotnet test` and most build tools
behave well; anything drawing a live display will not look the same.

FR-042 is therefore met precisely: input reaches the command, its exit code is passed through
unchanged, and its output content is unchanged — but its *presentation* may differ where the program
adapts to a terminal. A ConPTY on Windows would close that gap and is recorded as the answer if the
cost proves unacceptable; it is a platform-specific P/Invoke and a second I/O path, which is a lot to
carry for colour in the secondary input mode.

**What the wrapper must never do**: choose a command, modify one, retry one, run a second, or run
anything through a shell. FR-044 is the requirement; the argument vector arrives as an array and is
passed as an array.

**On exit 0 it is transparent**: nothing is captured, no case is created, and the store is not
opened. Section 4.2 requires this, and it is also what makes the wrapper safe to put in front of a
command a developer runs fifty times a day.

**On failure it prints, and starts nothing** (settled in clarification). Section 4.2's illustration
reads `→ opened in Backstory (case #12)`, and the literal reading — the wrapper starts the interface —
would have the wrapper leave a process behind after its command ended. That is the daemon question
asked in a new place, and Week 3 already answered its twin: Backstory prints its URL rather than
opening a browser, because launching is starting a process Principle VI does not name. So the wrapper
writes the case identifier and the address to read it at, and exits:

```
✗ exit 1 — captured 340 lines → case 12 · http://127.0.0.1:7717/
```

The developer starts `backstory serve` themselves if it is not already running. The case is in the
store either way, which is the part that mattered; what is saved is a process nobody asked for.

---

## R9 — What a run does to the host's lifetime

**Decision**: nothing. A run does not keep the host alive, and closing the interface kills the run.

**Rationale**: this looks like a bug and is Principle IV. The obvious kindness is to let a long agent
run finish after the developer closes the tab — and that is precisely "something running when the
developer is not looking", with the additional property that the something is editing their source
code. `HostLifetime` stays exactly as it is; the poll of R4 is a heartbeat, so a developer watching a
run is a developer present, and one who closes the tab stops both.

FR-020 and SC-004 are then the same mechanism read twice: the host exits, the job object closes,
every descendant dies.

---

## What this changes about the ban lists

Week 2 narrowed the process ban to one project. Week 3 narrowed listening to one project and
*tightened* the default list while doing it. Week 4 adds two more narrowings, which is the most any
week has added, and the burden is on this feature to show that each is the smallest one that works.

| List | Used by | Relaxes | Still bans |
|---|---|---|---|
| `BannedSymbols.Agent.txt` | `Backstory.Agent` (new) | `Process` | network, listening, file writes, clock, reflection |
| `BannedSymbols.Wrapper.txt` | `Backstory.Wrapper` (new) | `Process` | network, listening, file writes, clock, reflection |

Both are copies of `BannedSymbols.Git.txt` with a different project attached, which is deliberate:
three projects may start a process, none may write a file, none may dial out, and each does one job.
`BanNarrowingTests` gains the same assertions it makes for Git — that each list still carries every
ban it is not narrowing, and that no fourth project has picked up `Process`.

**The clock stays banned in both.** A run's start and end instants are read at the delivery edge and
passed inward, exactly as an analysis is. It is tempting to let a runner time itself; that is the
same mistake `LineAttribution.AuthoredAt` already caught once.
