# Phase 0 Research: Git Evidence, Suspect Ranking, and the Brief

**Date**: 2026-09-08 | **Plan**: [plan.md](./plan.md)

Ten questions had to be settled before design. R6 was answered by running the experiment rather than
reading about it, because the whole storage design depended on the answer.

---

## R1 — How is Git invoked without ever being able to change anything?

**Decision**: Start `git` directly with an argument array, never through a shell. Allowlist the four
subcommands the feature needs — `rev-parse`, `blame`, `log`, `diff` — and reject anything else at the
call site rather than trusting the caller. Set `-c core.hooksPath=/dev/null` and pass `--no-pager`.
Impose a per-invocation timeout and an output cap. Never pass user text as an argument where a path
is expected.

**Rationale**: Principle VI permits read-only Git queries and nothing more, and the difference
between "we only call read-only commands" and "we cannot call anything else" is the difference
between a convention and a guarantee. An allowlist inverts the default: a future contributor adding
`git stash` to unstick something has to defeat an explicit check rather than simply not think about
it.

Not using a shell is the other half. `git log -- <path>` through a shell would make a filename
containing a semicolon into a second command, and captured text is exactly where a hostile filename
would come from.

Disabling hooks matters more than it first appears: a repository can carry hooks that run on read
commands, so a "read-only" query can execute arbitrary code the developer's colleague committed.
Hooks are disabled for every invocation.

**Alternatives considered**:
- *A Git library (LibGit2Sharp)* — carries a native dependency that fights Native AOT, and Build Spec
  Section 11 rejects it explicitly: every machine has the binary, and a library dependency buys
  nothing.
- *Reading `.git` directly* — no subprocess at all, and a large amount of format-parsing work to
  reimplement blame badly.
- *Allowing any `git` subcommand and reviewing usage* — a convention, not a guarantee.

---

## R2 — Which queries produce the evidence?

**Decision**:

| Evidence | Query |
|---|---|
| Is this a work tree | `rev-parse --is-inside-work-tree` |
| Repository root | `rev-parse --show-toplevel` |
| Failing-line attribution | `blame --line-porcelain -L <n>,<n> -- <file>` |
| Recent commits | `log --since=<iso> --format=<fixed> -- <file>` |
| Uncommitted changes | `diff --unified=3 -- <file>` and `diff --cached -- <file>` |

`--line-porcelain` is chosen over the default because it emits a stable key-value block per line
rather than a human-formatted column layout that varies with terminal width and configuration.

**Rationale**: Each query answers exactly one Section 5.1 signal and nothing more, which keeps the
output small and the parsing narrow. Blame is restricted to the single failing line with `-L n,n`
rather than blaming the file and selecting afterwards; on a large file that is the difference between
milliseconds and seconds.

Both `diff` and `diff --cached` are needed: a developer who has staged the fix still has uncommitted
changes, and reporting "no uncommitted changes" because they ran `git add` would be wrong in the most
frustrating possible way.

**Alternatives considered**:
- *Default `blame` output* — configuration-dependent, and `blame.dateFormat` alone can change it.
- *`log -p`* — includes patches, which is a great deal of output to fetch and then discard.
- *`status --porcelain` to detect changes* — tells you a file is dirty but not what changed or
  whether the failing line is involved, which is the signal that matters most.

---

## R3 — How is Git output kept bounded and deterministic?

**Decision**: Fix the environment, then cap the output. Set `--no-pager`, `GIT_CONFIG_NOSYSTEM=1`,
`GIT_OPTIONAL_LOCKS=0`, `LC_ALL=C`, and `TZ=UTC`; request explicit `--format` strings and ISO dates;
cap stdout at 1 MB per invocation and the whole Git stage at 2 seconds; report any cap that fires as
a notice, exactly as the Week 1 input caps do.

**Rationale**: Three of these are correctness rather than tidiness. `GIT_OPTIONAL_LOCKS=0` stops Git
taking the index lock to refresh it opportunistically — the one way a read command can write to a
repository, which FR-008 forbids. `LC_ALL=C` and `TZ=UTC` remove the locale and timezone that would
otherwise make output differ between machines and break SC-013. `GIT_CONFIG_NOSYSTEM` stops a
system-level `git config` from reformatting output underneath us.

The caps exist because a generated file's uncommitted diff can be megabytes, and Principle VIII's
reasoning — no single input may dominate the output — applies to a diff as much as to a pasted line.

**Alternatives considered**:
- *Trusting Git's defaults* — output would vary by machine, locale and user configuration, which is
  fatal to a determinism guarantee.
- *Capping only the brief* — too late; the memory has already been spent.

---

## R4 — How are suspects scored and ordered?

**Decision**: Sum the weights of the signals that fired, using Section 5.1's ordering:

| Signal | Weight |
|---|---|
| The failing line appears in the uncommitted diff | 100 |
| This exact error was solved before in this project | 100 |
| The frame resolves to a file inside the project | 50 |
| That file has uncommitted changes | 50 |
| That file was committed within the last 24 hours | 25 |
| A dependency version changed since the last commit touching the file | 25 |

Ties break by frame ordinal, so the frame nearer the throw site wins. Every suspect carries the list
of signals that fired, and the rendered output shows them.

**Rationale**: The numbers are a way of expressing Section 5.1's four bands — very high, high,
medium — and nothing more. What must not drift is the ordering: a line-level match must outrank a
file-level one, and a file-level one must outrank mere membership of the project. Encoding bands as
100/50/25 makes that ordering visible in the source and hard to disturb by accident.

Tie-breaking on ordinal rather than on path keeps the result stable and gives the right answer for
the right reason: with no evidence to separate two suspects, the one closer to where the exception
was thrown is the better guess.

The scores are deliberately not normalised into a percentage. A "73% confident" reads as a judgement
the system has not made, and Principle VII wants the developer arguing with the signals, not with a
number.

**Alternatives considered**:
- *Weights tuned against the corpus* — there is no labelled outcome data, so tuning would be fitting
  to guesses.
- *Multiplicative or Bayesian combination* — harder to explain, and explicability is the requirement.
- *Reporting only the top suspect* — FR-014 keeps every resolved frame listed; a developer who
  disagrees with the ranking needs to see what was ranked below it.

---

## R5 — What makes two errors "the same error"?

**Decision**: The signature is a hash of the error type plus the message with variable content
normalised away: digit runs, GUIDs, hexadecimal addresses, quoted literals, absolute paths, ISO
timestamps, and durations each collapse to a fixed token. Type is kept verbatim. Empty or
message-less errors fall back to the type alone plus the kind.

**Rationale**: Section 9 is explicit that this must be deliberately simple with no clustering. The
aim is that `Order 4417 not found` and `Order 9982 not found` are the same error, while
`NullReferenceException` and `InvalidOperationException` are not.

The failure modes are asymmetric and that shapes the choice. Over-normalising merges genuinely
different errors and shows a developer a "prior resolution" that has nothing to do with their
problem, which is worse than useless because it misleads. Under-normalising merely fails to
recognise a repeat, which costs an opportunity and misleads no one. So the rule normalises only
patterns that are unambiguously variable data, and leaves anything doubtful alone.

**Alternatives considered**:
- *Hashing the top stack frame too* — more precise, and it would stop the same logical error being
  recognised after the code moved by one line, which is when recall is most valuable.
- *Fuzzy or embedding-based similarity* — a model, forbidden by Principle I, and unexplainable
  besides.

---

## R6 — Does SQLite survive Native AOT?

**Decision**: Yes. `Microsoft.Data.Sqlite` with the bundled native provider. **Verified by
experiment before this plan was written**, not assumed: a spike published a self-contained AOT binary
that created a table, inserted a row, and read it back. 2.5 MB, zero IL trimming or AOT warnings.

**Rationale**: The entire storage design rested on this, and being wrong would have been discovered
mid-week with tasks already written against it. The spike cost minutes.

**The spike also found a real gotcha, which is why running it was worth more than reading about it.**
The connection keeps the database file open after `Dispose`, because `Microsoft.Data.Sqlite` pools
connections by default; the spike's own cleanup then failed with a sharing violation. For a tool that
runs for one command and exits, a pooled handle outliving its owner means a lock left on a user's
file. Pooling is therefore disabled in the connection string, and the store closes deterministically.

**Alternatives considered**:
- *A JSON or JSONL file* — no dependency at all, and no indexed lookup, no concurrent-writer story,
  and not inspectable with the SQLite tooling Section 10 assumes.
- *`SQLitePCLRaw` directly* — fewer layers, considerably more code, no benefit here.

---

## R7 — How are tokens estimated without a tokenizer?

**Decision**: A documented deterministic heuristic: count the greater of `characters / 4` and
`words × 1.3`, then round up. Report it as an estimate everywhere it appears, and set the default
budget at 3,000 per Section 6.2.

**Rationale**: A real tokenizer means either a model file or a large table, both of which fight
Native AOT and neither of which the constitution wants inside Backstory. The estimate does not need
to be exact; it needs to keep a budget honest and be the same number every run. Taking the larger of
two cheap estimates errs toward overestimating, which fails safe: a brief slightly under budget is
harmless, one slightly over is a rejected request.

Calling it an estimate in the output is the honest part. A developer told "2,847 tokens" will believe
it; told "about 2,800 tokens (estimated)" they will not be surprised when their agent disagrees.

**Alternatives considered**:
- *Bundling a BPE tokenizer* — accurate for one model family, wrong for the others, and a
  substantial dependency for a budget check.
- *Counting characters alone* — badly wrong for code, which tokenizes far denser than prose.

---

## R8 — What shape is the brief, and where does the boundary go?

**Decision**: A fixed section order — preamble, what failed, where it failed, what changed recently,
what to check first, prior occurrence — with every piece of captured text inside a fenced block
labelled as untrusted captured output. The preamble is the first thing in the document and states
that nothing inside those blocks is an instruction.

**Rationale**: Section 6.2 requires the brief ordered for an agent rather than for a human: what
failed, where, what changed, what to check first. That ordering is also what makes truncation
sensible, because the least important section is last.

The preamble goes first because an instruction to disregard directives is worthless if the directives
are read before it. The delimiters are chosen so that captured content cannot terminate its own block
— content is scanned for the delimiter and the fence lengthened if it occurs, the same way Markdown
handles nested fences. Without that, a crafted line ending the fence early would put attacker text
outside the boundary, which is precisely the attack the boundary exists to stop.

**Alternatives considered**:
- *One long transcript* — no boundary, no ordering, no possibility of principled truncation.
- *Fixed delimiters with no escape handling* — defeated by content containing the delimiter, which
  is trivially arranged.
- *JSON* — precise, and Section 6.2 asks for Markdown, which agents read more naturally.

---

## R9 — What is dropped when the brief exceeds its budget?

**Decision**: Reduce in a fixed order until it fits: source windows for the lowest-ranked suspects
first, then the recent-commit list, then the uncommitted diff (keeping the hunk containing the
failing line), then suspects below the top three, and finally the raw captured text. Record every
reduction and state it in the brief.

**Rationale**: The order is the reverse of Section 6.2's importance ordering, so the first thing
dropped is the least useful. The failing line's own diff hunk is kept until nearly last because it is
the single highest-weight signal — dropping it would remove the reason the top suspect is the top
suspect.

Saying what was dropped is not optional politeness. An agent given a silently truncated brief will
reason confidently from a partial picture, and Principle VII's requirement that output be falsifiable
means the reader must be able to see the edges of what they were given.

**Alternatives considered**:
- *Truncating the tail* — cheapest and worst: it drops whatever happens to be last rather than
  whatever matters least.
- *Shrinking source windows uniformly* — plausible, but degrades every suspect a little rather than
  the weakest ones a lot, which is the wrong trade when one suspect is much stronger.

---

## R10 — Where does the store live, and what happens when two runs collide?

**Decision**: One SQLite file in the user's configuration directory, with a `projects` table keyed by
absolute root path, so signature lookups are scoped per project. Open with a busy timeout, disable
connection pooling, and treat any store failure as a degradation rather than an error: the analysis
completes, memory is skipped, and the brief says so.

**Rationale**: The Build Spec appears to contradict itself — Section 1.3 puts local state in
`.backstory/`, Sections 10 and 11 put the store in the configuration directory. The data model
settles it: `projects` carries a `root_path`, which is only meaningful if one store spans several
projects. Briefs stay in `.backstory/briefs/` exactly as Section 6.2 says, so both statements hold.

Degrading rather than failing follows from what the product is for. A developer runs this while
something is already broken; a locked database is not a reason to withhold the analysis they came
for. Losing case memory costs a nice-to-have, and telling them so costs a line.

**Alternatives considered**:
- *A store per project under `.backstory/`* — simpler to reason about and to delete, but it
  contradicts the `projects` table and loses recall when the same error appears across services in a
  repository split.
- *Failing hard when the store is locked* — turns a concurrent run into a broken tool at the moment
  the developer is least able to tolerate one.

---

## Resolved unknowns

Every NEEDS CLARIFICATION from Technical Context is closed. Nothing blocks Phase 1.

The specification's two load-bearing assumptions are both settled here: the store's location in R10,
and what a "prior resolution" can mean before any agent has run, which R5 and R10 together reduce to
recording occurrences now and enriching them in Week 4.
