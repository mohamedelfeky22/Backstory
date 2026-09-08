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

Sixteen admissible samples against the thirty SC-003 requires.

| Sample | Language | What it exercises |
|---|---|---|
| `dotnet-sync-nullref` | C# | Plain synchronous throw, full location info |
| `dotnet-async-await` | C# | Async method (.NET 10 unwinds the state machine) |
| `dotnet-lambda-closure` | C# | `<>c__DisplayClass` closure frame |
| `dotnet-local-function` | C# | `g__inner|N_M` local function frame |
| `dotnet-inner-exception` | C# | `--->` inner-exception chain |
| `framework-only` | C# | Nothing should resolve (SC-008 negative case) |
| `dotnet-ef-concurrency` | C# | Deep framework stack: 10 frames, 3 the developer's, plus a `lambda_method15` dispatch stub |
| `dotnet-linq-lambda-nullref` | C# | Throw site inside a closure; same file resolved at two lines |
| `dotnet-container-posix-paths` | C# | POSIX container paths (`/app/...`) remapped onto a Windows checkout |
| `dotnet-ambiguous-controller` | C# | **Genuine tie.** Two projects own `Controllers/HomeController.cs`; the resolver must refuse to choose |
| `dotnet-release-no-symbols` | C# | **Release build.** No frame carries a path; namespace must not be mistaken for ownership |
| `dotnet-ci-github-actions` | C# | **CI runner paths** (`/home/runner/work/<repo>/<repo>/...`) and an error code in the header |
| `dotnet-xunit-assert-failure` | C# | **Test-runner output.** Classifies as `test`; xUnit's own frames carry real paths that must not resolve |
| `generic-python-keyerror` | Python | `File "path", line N` quoted form |
| `generic-python-syntaxerror` | Python | Relative path, interpreter-internal frames |
| `generic-node-typeerror` | Node | `path:line:col`, `node:internal/*` frames |

Every one came from a program that genuinely crashed; none was hand-written. The seven
`dotnet-*` samples beyond the first six were supplied from real repositories
(HealthRecordApp, Movies, DbUpDemo, UnitTesting-Example).

Four of them found defects on arrival, which is the whole argument for the admissibility
rule. Between them they exposed frames being dropped for want of a namespace, an error
code in a header defeating classification, .NET test output never reaching the .NET
parser, and the corpus harness carrying its own copy of the routing it was supposed to
be testing. No synthetic trace had found any of these, because a trace you write by hand
is a trace shaped by what you already believe.

**Still needed: 14 more.** The shapes most worth capturing next:

- **Top-level statements** (`Program.<Main>$(String[] args)`), the .NET 6+ default, whose
  mangled entry point the demangler has never seen.
- **A .NET Framework 4.8 trace**, where async frames still print as
  `<M>d__N.MoveNext()`. Modern .NET unwinds them, so that demangling path is currently
  exercised only by unit tests.
- **A trace carrying a secret** — a connection string in an exception message — so
  redaction is proven end to end on real output rather than in isolation.
- **A three-deep inner-exception chain**, since every sample so far stops at two.
- **A file that moved after the crash**, producing `file_unreadable` from real use.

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
