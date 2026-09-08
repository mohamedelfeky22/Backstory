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

**Thirty admissible samples. SC-003 passes at 100% accuracy.**

Seven ecosystems. Every sample came from a program that genuinely crashed; not one was
hand-written.

### Reference language (C# / .NET) — 13

| Sample | What it exercises |
|---|---|
| `dotnet-sync-nullref` | Plain synchronous throw, full location info |
| `dotnet-async-await` | Async method (.NET 10 unwinds the state machine) |
| `dotnet-lambda-closure` | `<>c__DisplayClass` closure frame |
| `dotnet-local-function` | `g__inner|N_M` local function frame |
| `dotnet-inner-exception` | `--->` inner-exception chain |
| `framework-only` | Nothing should resolve (SC-008 negative case) |
| `dotnet-ef-concurrency` | Deep framework stack; `lambda_method15` dispatch stub |
| `dotnet-linq-lambda-nullref` | Throw site inside a closure; one file at two lines |
| `dotnet-container-posix-paths` | POSIX container paths remapped onto a Windows checkout |
| `dotnet-ambiguous-controller` | **Genuine tie** — the resolver must refuse to choose |
| `dotnet-release-no-symbols` | Release build; namespace is not ownership |
| `dotnet-ci-github-actions` | CI runner paths; error code in the header |
| `dotnet-xunit-assert-failure` | Test-runner output; xUnit's own paths must not resolve |

### Generic fallback — 17, across six ecosystems

| Sample | Language | What it exercises |
|---|---|---|
| `generic-python-keyerror` | Python | `File "path", line N` quoted form |
| `generic-python-typeerror` | Python | Four frames, all resolving |
| `generic-python-syntaxerror` | Python | Relative path, interpreter-internal frames |
| `generic-python-custom-exception` | Python | Dotted custom exception that mimics a .NET type name |
| `generic-python-nested-keyerror` | Python | The plain case, kept deliberately |
| `generic-node-typeerror` | Node | `path:line:col` |
| `generic-node-undefined` | Node | V8 `at Fn (path:line:col)` |
| `generic-node-pg-econnrefused` | Node | **Everything in a dependency** — nothing should resolve |
| `generic-node-json-syntaxerror` | Node | Extensionless `bin/www` is not extracted (documented trade) |
| `generic-java-nullpointer` | Java | Bare filename, no path; classifies as `exception` |
| `generic-java-caused-by` | Java | `Caused by` chain; root cause resolves but appears last |
| `generic-go-panic` | Go | Location on its own line with a `+0x` offset |
| `generic-go-goroutine-panic` | Go | **Filename collision with the standard library** (documented) |
| `generic-ruby-nomethod` | Ruby | ``path:line:in `method'`` |
| `generic-ruby-activerecord` | Ruby | `::` namespacing; bundled gem must not resolve |
| `generic-php-pdoexception` | PHP | Both `path:42` and `path(42)` in one trace |
| `generic-php-laravel-notfound` | PHP | Backslash namespacing; vendor frames must not resolve |

## What the corpus found

Eight samples exposed a defect on arrival. That is the entire argument for the
admissibility rule, and it is worth keeping the list where it can be read:

- frames dropped for want of a dotted namespace (`lambda_method15`)
- an error code in a header defeating classification (`NpgsqlException (0x80004005)`)
- .NET test output never reaching the .NET parser
- a path running backwards through an opening bracket (`validateUser(AuthManager.java`)
- a routing rule preferring frame count over usable locations
- Python tracebacks routed to the .NET parser by a dotted exception name
- the generic extractor unable to read Python's quoted `File "path", line N`
- the corpus harness carrying its own copy of the routing it was meant to test

No hand-written trace found any of them, because a trace you write is shaped by what
you already believe.

## Known limitations, recorded rather than worked around

Two samples document behaviour that is wrong or incomplete, deliberately:

- **`generic-go-goroutine-panic`** — the Go standard library's `server.go` resolves to
  the project's own `server.go`. Suffix matching had a unique candidate and no way to
  know better. Not ambiguity, so the FR-013 refusal never fires. Fixing it needs a
  decision: a per-ecosystem list of dependency roots is the adapter thinking Principle
  IX forbids, and a two-segment minimum would break Java entirely.
- **Frame ordering across ecosystems** — Python and Java print outermost-first, Node
  and .NET innermost-first. The top suspect is therefore the entry point in some
  ecosystems and the failure site in others. Both orderings are represented so the
  difference is visible rather than surprising.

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
