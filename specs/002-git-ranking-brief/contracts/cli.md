# Contract: Command Line Interface (Week 2 additions)

**Date**: 2026-09-08 | **Week 1 contract**: [../../001-stack-trace-resolution/contracts/cli.md](../../001-stack-trace-resolution/contracts/cli.md)

Week 1's surface is unchanged. Week 2 adds the brief, the case store, and the switches that bound
Git.

## New flags

| Flag | Type | Default | Meaning |
|---|---|---|---|
| `--brief` | bool | `false` | Generate the brief, print it to stdout, and write it under `.backstory/briefs/` |
| `--budget` | int | `3000` | Token budget for the brief |
| `--since` | duration | `7d` | Recency window for commit history |
| `--no-git` | bool | `false` | Skip Git evidence entirely |
| `--no-memory` | bool | `false` | Skip the case store — neither read nor written |
| `--mark-solved` | bool | `false` | Mark the matching case solved and exit |
| `--deny-list` | path | — | Additional literal strings and patterns to redact (FR-034) |

There is still **no flag that disables redaction**. `--deny-list` only ever adds.

`--no-git` and `--no-memory` exist because both touch state outside the analysis, and a developer who
wants to know exactly what a command will do deserves a way to say "just the trace". They are also
how the determinism tests isolate the parts that vary.

## Streams and exit codes

Unchanged from Week 1. stdout carries the analysis, or the brief under `--brief`, and nothing else.

| Code | Meaning |
|---|---|
| `0` | At least one frame resolved |
| `1` | Ran correctly; nothing resolved |
| `2` | Usage error, unreadable project, or I/O failure |

**These are `analyze`'s codes.** `bst <command>` — the wrapper added in Week 4 (feature 004) — has
none of its own: it returns whatever the developer's command returned, or `127` when that command
cannot be started. See [feature 004's wrapper contract](../../004-agent-loop/contracts/wrapper.md),
which also records why `bst no-such-verb` is now a missing command rather than a usage error.

**A failure to read Git or the store is not exit 2.** Both degrade: the analysis completes, the
missing evidence is named, and the exit code still reflects whether frames resolved. A developer
whose repository is mid-rebase should still get their stack trace resolved.

## Git invocation contract

Binding on `Backstory.Git`, and the reason that project exists.

**Allowlisted subcommands — nothing else may be invoked:**

```
rev-parse    blame    log    diff    status
```

`status` was added in Week 4 (feature 004), and the addition is recorded rather than absorbed: a
file the agent *created* has nothing to diff against, so an untracked path is invisible to every
other query on this list, and FR-025 of that feature says every changed file appears in the
solution. It is read-only, and Principle VI permits read-only Git queries without naming a number —
but the allowlist exists so that growing it is a decision somebody takes.

**Every invocation:**

- runs `git` directly with an argument array; **never through a shell**
- passes `--no-pager`
- sets `GIT_OPTIONAL_LOCKS=0` — stops Git taking the index lock, the one way a read command can
  write to the repository
- sets `GIT_CONFIG_NOSYSTEM=1`, `LC_ALL=C`, `TZ=UTC` — removes the machine-specific configuration,
  locale and timezone that would otherwise break determinism
- disables hooks, because a repository can carry hooks that run on read commands
- separates flags from paths with `--`
- times out, and caps captured stdout

**Never:** `add`, `commit`, `checkout`, `switch`, `stash`, `reset`, `clean`, `fetch`, `pull`, `push`,
`gc`, `prune`, `config --set`, or any write. The allowlist makes this structural rather than a matter
of discipline: adding a write means defeating an explicit check, not merely forgetting a rule.

## Guarantees added this week

Week 1's five still hold. Three more:

6. **The repository is never modified.** Working tree, index, object store and reflog are
   byte-identical after a run (SC-010).
7. **Nothing is written outside `.backstory/` and the case store.** Enforced at runtime by a path
   guard, because a compile-time ban cannot tell one directory from another.
8. **No captured text reaches the brief outside the untrusted-content boundary** (SC-006).
