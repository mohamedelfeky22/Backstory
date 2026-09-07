# Contract: Command Line Interface

**Date**: 2026-09-07 | **Feature**: [spec.md](../spec.md) | **Research**: [research.md](../research.md)

The command surface for the Week 1 headless analyser. This is the contract the corpus runner and,
later, the Week 4 CLI wrapper both depend on.

## Invocation

```
backstory analyze [flags]
```

Captured output arrives on **stdin** or via `--input`. Exactly one source must be supplied;
supplying both is a usage error.

```bash
# From a pipe — the primary shape
dotnet test 2>&1 | backstory analyze --project .

# From a file
backstory analyze --input crash.txt --project D:/Projects/App

# Machine-readable, for corpus assertions
backstory analyze --input crash.txt --project . --json
```

The binary is `backstory`; `bst` is an install-time alias for the same binary, never a second
artefact. `bs` must not ship.

## Flags

| Flag | Type | Default | Meaning |
|---|---|---|---|
| `--project` | path | working directory | Project root to resolve frames against |
| `--input` | path | — | Read captured output from this file instead of stdin |
| `--json` | bool | `false` | Emit the machine-readable document instead of text |
| `--context` | int | `10` | Source lines either side of the failing line (FR-014) |
| `--max-frames` | int | `512` | Frame parse cap (R8) |
| `--max-windows` | int | `25` | Source window cap (R8) |
| `--version` | bool | `false` | Print version and exit `0` |

### There is no way to disable redaction

Deliberately. Principle VIII requires masking before *any* display and admits no exception, so the
command surface offers no flag, environment variable, or build tag that turns it off.

An earlier draft carried a `--no-redact` flag guarded to non-terminal stdout, on the reasoning that
corpus tests need to assert on unmasked text. That reasoning was wrong twice over: piping to a file
is still output, and a bypass that exists can be reached by a caller that was never considered.
Tests assert on the `RedactionReport` counts and on the position of `[redacted: …]` markers instead,
which verifies the same behaviour without ever producing an unmasked byte.

## Streams

| Stream | Carries |
|---|---|
| stdin | Captured output, when `--input` is absent |
| stdout | The analysis — text, or JSON under `--json`. Nothing else, ever |
| stderr | Diagnostics, warnings, cap notices in text mode, usage errors |

Keeping stdout free of diagnostics is what lets the corpus runner consume it directly.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | At least one frame resolved into the project |
| `1` | Ran correctly; nothing resolved (FR-021, SC-008) |
| `2` | Usage error, unreadable project, or I/O failure |

`1` and `2` are deliberately distinct: the Week 4 wrapper opens a case on `1` but reports a broken
invocation on `2`.

## Text output shape

Illustrative, not a parsing target — `--json` is the stable surface.

```
System.NullReferenceException
  Object reference not set to an instance of an object.

SUSPECTS  2 of 14 frames resolved into this project

▸ OrderService.Process — D:\Projects\App\src\Services\OrderService.cs:88
      86 |     var customer = _repo.Find(order.CustomerId);
      87 |
  →   88 |     return customer.Address.PostCode;
      89 | }

  OrderController.Post — D:\Projects\App\src\Controllers\OrderController.cs:42

UNRESOLVED  12 frames
  9  not in project        System.*, Microsoft.AspNetCore.*
  2  no file info          missing debug symbols
  1  ambiguous             Program.cs matched 3 files

REDACTED  1 value  ([redacted: connection_string])
```

Every unresolved frame is accounted for by reason. The counts must sum to the total, so no frame
can vanish silently — Principle VII in the rendering layer.

## Guarantees

These hold for every invocation and are the CLI-level expression of the constitution:

1. **No network.** Zero requests, verifiable by packet capture (SC-005).
2. **No writes.** Every file under `--project` is byte-identical after the run (SC-006).
3. **No project commands.** Nothing from the project is executed — no build, no test, and in this
   feature not even `git`.
4. **Deterministic.** Identical input against an unchanged project yields byte-identical stdout
   (SC-007).
5. **Bounded.** All five caps from R8 apply, and each one that fires is reported.

## Stability

`--json` output is the contract for the corpus runner and is versioned by `schema_version`. The
text rendering may change freely between builds. Flags may be added; existing flag meanings and
exit codes may not change without a schema version bump.
