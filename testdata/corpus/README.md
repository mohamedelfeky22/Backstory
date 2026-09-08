# Corpus

Real stack traces with human-confirmed answers. This directory is what decides whether Week 1
actually works — SC-003 requires **at least 30 admissible samples with 95% top-user-frame
accuracy**, and that gate is the difference between a parser that works and one that agrees with
itself.

## Admissibility

A sample counts toward SC-003 only if **both** hold:

1. The trace came from a **real failure**. Not hand-written, not generated, not edited beyond
   redaction.
2. A **human confirmed** the expected file and line by looking at the code.

Synthetic traces are inadmissible. The spec says so explicitly, and the reason is worth restating:
a parser tested against traces invented by the parser's author only ever confirms the author's
assumptions. The whole value of the corpus is that reality disagrees with you.

If you must redact a path or a credential before committing a sample, redact it — but do not
otherwise reshape the text. Wrapped lines, odd indentation, duplicated frames and truncation are
exactly the input this tool has to survive.

## Layout

One directory per sample:

```
testdata/corpus/<sample-name>/
├── trace.txt      # verbatim captured output
├── project.txt    # newline-separated relative paths: a synthetic project tree
└── expected.json  # the confirmed answer
```

### `trace.txt`

The captured output exactly as it appeared. Do not strip ANSI codes or fix line wrapping — the
capture layer is supposed to handle those, so leaving them in is what tests it.

### `project.txt`

A newline-separated list of project-relative file paths, standing in for a real checkout:

```
src/Services/OrderService.cs
src/Controllers/OrderController.cs
src/Program.cs
tests/Services/OrderServiceTests.cs
```

This exists so a sample stays a few kilobytes instead of vendoring an entire repository. The
manifest feeds the same lookup code the real filesystem walk feeds, so resolution is genuinely
exercised rather than mocked.

Include the *decoys*. If the real project has three `Program.cs` files, list all three — that is
precisely the ambiguity case the resolver must refuse to guess at.

### `expected.json`

```json
{
  "source": "MyApp — NullReferenceException during checkout, 2026-09-03",
  "confirmedBy": "human",
  "kind": "exception",
  "errorType": "System.NullReferenceException",
  "topUserFrame": {
    "path": "src/Services/OrderService.cs",
    "line": 88,
    "symbol": "OrderService.Process"
  },
  "notes": "Async frame — appears as <Process>d__12.MoveNext() in the raw trace."
}
```

`topUserFrame` is what SC-003 measures. Extra per-frame detail may be recorded but is not gated.

Set `topUserFrame` to `null` for a sample where the correct answer is *nothing resolves* — a
framework-only trace, for instance. Those samples matter: SC-008 requires a clear exit-1 rather
than a crash or an empty result, and a corpus with no negative cases cannot test that.

## Current contents

Nine admissible samples against the thirty SC-003 requires.

| Sample | Language | What it exercises |
|---|---|---|
| `dotnet-sync-nullref` | C# | Plain synchronous throw, full location info |
| `dotnet-async-await` | C# | Async method (.NET 10 unwinds the state machine) |
| `dotnet-lambda-closure` | C# | `<>c__DisplayClass` closure frame |
| `dotnet-local-function` | C# | `g__inner|N_M` local function frame |
| `dotnet-inner-exception` | C# | `--->` inner-exception chain |
| `framework-only` | C# | Nothing should resolve (SC-008 negative case) |
| `generic-python-keyerror` | Python | `File "path", line N` quoted form |
| `generic-python-syntaxerror` | Python | Relative path, interpreter-internal frames |
| `generic-node-typeerror` | Node | `path:line:col`, `node:internal/*` frames |

Every one came from a program that genuinely crashed; none was hand-written.

**Still needed: 21 more.** The gap is not sample count for its own sake — it is the
shapes these nine cannot cover, all of which need traces from a real codebase:

- traces recorded on a **CI build agent**, so build-path remapping is proven against real
  agent paths rather than a constructed one
- **deep framework stacks** (ASP.NET, EF) where two frames matter out of forty
- **genuine filename ambiguity**, a solution with three `Program.cs` files, so the
  tie-refusal is exercised outside a unit test
- a **release build without debug symbols**, so `no_file_info` is seen in the wild

## Naming

Describe the failure, not the file: `nullref-orderservice`, `ci-buildpath`, `async-movenext`,
`ambiguous-program-cs`, `framework-only`, `generic-eslint`.

## Coverage worth having

The gate is 30 samples, but breadth matters more than count. Aim to include:

- a plain synchronous exception with full location info
- an async/`MoveNext` state machine frame
- a lambda and a local function frame
- a trace with build-machine absolute paths from CI
- a trace whose filename is ambiguous across projects
- a trace with no debug symbols (no file or line)
- an inner-exception chain (`--->`)
- a framework-only trace where nothing should resolve
- output from a non-.NET toolchain, for the generic fallback
- a trace containing a credential, for the redaction path
