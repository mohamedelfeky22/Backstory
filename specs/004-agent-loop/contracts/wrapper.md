# Contract: The CLI Wrapper

**Date**: 2026-09-09 | **Feature**: [../spec.md](../spec.md) | **Week 2 CLI contract**: [../../002-git-ranking-brief/contracts/cli.md](../../002-git-ranking-brief/contracts/cli.md)

The second and last input mode. Build Spec Section 4.2.

```
$ bst dotnet test
  ... running
  ✗ exit 1 — captured 340 lines → case 12 · http://127.0.0.1:7717/
```

## Invocation

```
backstory <command> [args...]
bst <command> [args...]
```

Everything after the first non-option token is **the developer's command**, passed through untouched.
`bst --version` is Backstory's; `bst dotnet --version` is `dotnet`'s. The separator `--` ends
Backstory's own options explicitly where a command shares a flag name.

There is no `bs`. The constitution is normative on this.

## What it does

| Exit code of the command | Behaviour |
|---|---|
| `0` | **Transparent.** Nothing captured, no case created, the store is not opened. |
| non-zero | Output captured, analysed, a case created, and where to read it printed. |

The wrapper's own exit code **is the command's exit code**, always, including when analysis fails.
A developer's script that checks `$?` must not learn that Backstory was in the way.

**When the command cannot be started at all, the exit code is `127`** — the same answer a shell
gives for a program it cannot find, which is what a script already knows how to read.

This displaces one of Week 1's behaviours, and the displacement is inherent rather than incidental.
`bst dotnet test` means any leading token that is not a flag and not one of Backstory's own verbs is
the developer's program, so `bst no-such-verb` is a command that does not exist (127) rather than a
usage error (2). There is no way to tell the two apart without a list of every program on the
machine. A mistyped **option** is still exit 2, because an option is unambiguously Backstory's.

## Streams

| Stream | Handling |
|---|---|
| stdin | **Inherited.** The command stays interactive (FR-042). |
| stdout | Piped, written through to the terminal as it arrives, and teed to a buffer. |
| stderr | The same, to the same buffer, interleaved in arrival order. |

**The accepted cost**: a program that checks whether its output is a terminal will see that it is not.
Colour goes, progress bars go, and a few tools change format entirely. Content and exit code are
unchanged; presentation may not be. A pseudo-terminal would close the gap at the price of a
platform-specific second I/O path, and is recorded in [research.md](../research.md) R8 as the answer
if this proves unacceptable.

**Captured output is bounded** by the same input cap the paste path already enforces, and the cap
reports itself as a notice on the case exactly as a large paste does.

## What it prints

Only on failure, only after the command's own output, and only these two facts: the case identifier,
and the address to read it at.

```
✗ exit 1 — captured 340 lines → case 12 · http://127.0.0.1:7717/
```

**It starts nothing.** Not the interface, not a browser (FR-040). Section 4.2's "→ opened in
Backstory" is a printed line: a command-scoped process must not leave a longer-lived one behind, which
is Principle IV, and Week 3 answered the same question when it declined to open a browser. If no
interface is running the developer starts `backstory serve` themselves; the case is in the store
either way.

The word "log" does not appear in this output, or in any other.

## Guarantees

1. **One execution, and it is the developer's.** The argument vector is passed as an array. Never
   through a shell, never modified, never chosen by Backstory, never retried, never followed by a
   second command (FR-044).
2. **The exit code is the command's.**
3. **Success is invisible.** No case, no file, no store access, nothing on the terminal that was not
   the command's own.
4. **It lives for one command.** When the command exits, the wrapper exits (FR-043). Nothing is left
   running and there is nothing to stop.
5. **Redaction applies.** Captured output is redacted before it is stored or displayed, by the same
   path a paste takes, with no flag that disables it.

## What it never does

Run a command Backstory chose. Run a shell. Retry. Run a second command after the first. Capture on
success. Modify the command's arguments or environment. Start a process to display the result. Outlive
the command.
