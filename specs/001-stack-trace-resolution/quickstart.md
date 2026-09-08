# Quickstart: Validating Headless Stack Trace Resolution

**Date**: 2026-09-07 | **Plan**: [plan.md](./plan.md) | **Contract**: [contracts/cli.md](./contracts/cli.md)

How to run the Week 1 deliverable and prove it works. Every scenario below maps to a success
criterion in [spec.md](./spec.md); together they are the Week 1 exit check.

## Prerequisites

- .NET 10 SDK on PATH (`dotnet --version`)
- For a Native AOT publish only: MSVC C++ build tools (VS 2022 17.8+ or VS 2022 Build Tools
  with the "Desktop development with C++" workload). Not needed for `dotnet run` or `dotnet test`.
- A C#/.NET project on disk with a real captured exception from it
- No network access required — and scenario 5 proves none is used

## Build

```bash
dotnet build
dotnet run --project src/Backstory.Cli -- --version

# Single self-contained native binary (needs the C++ tools above):
dotnet publish src/Backstory.Cli -c Release -r win-x64
# -> src/Backstory.Cli/bin/Release/net10.0/win-x64/publish/backstory.exe  (~3 MB)

# Windows note: the ILCompiler shells out to vswhere.exe by bare name. If it is not
# on PATH the link step fails with a mangled command line naming the *previous*
# toolchain, which reads like a missing-compiler error and is not one. Fix:
#   PATH="/c/Program Files (x86)/Microsoft Visual Studio/Installer:$PATH"
```

Set `BST` to whichever binary you built, so the scenarios below read the same either way:

```bash
BST=src/Backstory.Cli/bin/Release/net10.0/win-x64/publish/backstory.exe
```

## Scenario 1 — See the source that failed (SC-001, P1)

The core demo. Everything else supports this.

```bash
$BST analyze --input testdata/corpus/dotnet-sync-nullref/trace.txt \
                        --project /path/to/your/dotnet/project
```

**Expect**: exit `0`; the exception type and message; at least one suspect showing an absolute path
and line number inside your project; a source window with the failing line marked.

**Fails if**: exit `1` with everything under `not in project` — that means resolution, not parsing,
is broken. Check `indexed_file_count` under `--json` first; a near-zero count means the skip list is
eating the project.

## Scenario 2 — Build-path remapping (SC-001, R3)

The case that decides whether traces from CI and from colleagues are usable at all.

```bash
# A trace whose frames carry paths from a build agent, not this machine
$BST analyze --input testdata/corpus/dotnet-ci-github-actions/trace.txt --project . --json \
  | jq '.frames[] | select(.resolved_path != null) | {file_ref, resolved_path}'
```

**Expect**: `file_ref` shows a foreign absolute path, `resolved_path` shows the local equivalent.

**Expect too**: a frame whose filename matches several project files is reported with
`unresolved_reason: "ambiguous"` rather than being resolved to a guess. A guess here is a defect,
not a convenience.

## Scenario 3 — User code separated from framework noise (P2)

```bash
$BST analyze --input testdata/corpus/dotnet-sync-nullref/trace.txt --project . --json \
  | jq '{total: (.frames|length), resolved: .resolved_count,
         reasons: [.frames[].unresolved_reason] | group_by(.) | map({(.[0]//"resolved"): length}) | add}'
```

**Expect**: the reason counts plus `resolved` sum exactly to `total`. Any shortfall means a frame
was dropped silently, which the invariant in the schema forbids.

## Scenario 4 — Generic fallback (SC-004, P3)

```bash
# Output from a language with no dedicated parser
$BST analyze --input testdata/corpus/generic-ruby-nomethod/trace.txt --project .
```

**Expect**: exit `0`, with any `path:line` reference located and its source shown. No adapter
machinery exists behind this — a plain fallback path (FR-018).

## Scenario 5 — No network (SC-005)

Constitutional. Principle III permits no request at all.

Three independent checks, because no single one is conclusive on its own.

**1. Compile time (strongest).** `BannedSymbols.txt` bans `HttpClient`, `HttpMessageHandler`,
`Socket`, `TcpClient`, `WebClient`, `WebRequest` and `Dns`, promoted to build errors via
`WarningsAsErrors`. A network call does not fail review — it fails the build.

```bash
grep -c 'System.Net' BannedSymbols.txt      # the ban list
grep -rn 'HttpClient\|System\.Net' src/     # expect no matches in source
```

**2. Runtime connection table** (Windows; no admin required):

```powershell
$p = Start-Process -FilePath $BST -ArgumentList @("analyze","--input","trace.txt","--project",".") `
                   -PassThru -NoNewWindow
$owned = @()
while (-not $p.HasExited) {
    $owned += Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 20
}
$owned.Count                                              # expect 0
(Get-NetUDPEndpoint -OwningProcess $p.Id -EA SilentlyContinue).Count   # expect 0
```

**3. Packet capture** (needs admin, and npcap on Windows):

```bash
# Linux/macOS
sudo tcpdump -i any -w backstory.pcap &
$BST analyze --input trace.txt --project .
sudo pkill tcpdump && tcpdump -r backstory.pcap | wc -l   # expect 0
```

**Expect**: zero packets attributable to the process.

### Result, 2026-09-08

Checks 1 and 2 pass on the Native AOT binary: **0 TCP connections and 0 UDP endpoints**
owned by the process across its lifetime, and no network API appears anywhere in `src/`.

Check 3 was not run — it needs administrator rights this environment does not have. Note
what check 2 can and cannot show: it samples the connection table every 20 ms, so a
connection opened and closed entirely between two samples would be missed. That gap is
what makes the compile-time ban the load-bearing guarantee rather than the observation —
the code cannot reach a socket API, so there is nothing to observe. Run check 3 on a
machine with admin rights before release to close the argument completely.

## Scenario 6 — No writes (SC-006)

```bash
# Before
find /path/to/project -type f -exec sha256sum {} + | sort > /tmp/before.txt
$BST analyze --input trace.txt --project /path/to/project
find /path/to/project -type f -exec sha256sum {} + | sort > /tmp/after.txt
diff /tmp/before.txt /tmp/after.txt   # expect no output
```

**Expect**: no differences. Backstory never writes to source (Principle VI, FR-023).

## Scenario 7 — Determinism (SC-007)

```bash
$BST analyze --input trace.txt --project . --json > /tmp/run1.json
$BST analyze --input trace.txt --project . --json > /tmp/run2.json
diff /tmp/run1.json /tmp/run2.json   # expect no output
```

**Expect**: byte-identical. Any difference — map iteration order, timestamps, absolute temp paths —
is a Principle I violation and must be fixed, not tolerated.

## Scenario 8 — Nothing resolves (SC-008)

```bash
echo "System.Exception: something broke" | $BST analyze --project .
echo "exit=$?"
```

**Expect**: exit `1`, and a plain statement that no frame resolved into the project. Not a crash,
not empty output, not exit `0`.

## Scenario 9 — Secrets masked (SC-009)

```bash
# Any trace whose resolved source contains a credential:
$BST analyze --input trace.txt --project . --json | jq '.redaction'

# There is deliberately no secrets sample in the corpus: traces contributed from real
# repositories should not carry live credentials, and a corpus is a poor place to keep
# one. Redaction is covered end to end by tests instead.
dotnet test --filter FullyQualifiedName~RedactorTests
```

**Expect**: a non-zero `count` with the kind broken out, and `[redacted: …]` markers in the source
window — visible, never silently removed (Principle VII).

## Scenario 10 — Performance (SC-002)

```bash
time $BST analyze --input trace.txt --project /path/to/midsize/repo
```

**Expect**: under 2 seconds. The path index walk dominates; if this misses, measure the walk before
optimising anything else (R5).

## The corpus gate (SC-003)

The one criterion that cannot be checked by hand. Corpus layout is defined in
[research.md](./research.md) R9 and [data-model.md](./data-model.md).

```bash
dotnet test --filter FullyQualifiedName~CorpusTests
```

**Expect**: at least 30 real samples, at least 95% with the top user-code frame resolved to the
confirmed file and line.

**Admissibility**: synthetic traces do not count. A sample qualifies only if it came from a real
failure and a human confirmed the expectation. Padding the corpus with generated traces would make
this gate meaningless — it would only confirm the parser agrees with itself.

## Week 1 exit check

**PASSED, 2026-09-08.** Verified against the Native AOT binary (3.0 MB, no runtime
install, ~140 ms startup).

| Check | Criterion | Result |
|---|---|---|
| Scenario 1 | SC-001 resolve + source window | pass |
| Scenario 2 | build-path remapping | pass (corpus: container, CI runner, Windows build paths) |
| Scenario 4 | SC-004 generic fallback | pass (six ecosystems) |
| Scenario 5 | SC-005 no network | pass (compile-time ban + 0 connections; full packet capture still needs admin) |
| Scenario 6 | SC-006 no writes | pass (checksums identical) |
| Scenario 7 | SC-007 determinism | pass (byte-identical) |
| Scenario 8 | SC-008 nothing resolves | pass (exit 1, clear message) |
| Scenario 9 | SC-009 redaction | pass (3 markers, counted) |
| Scenario 10 | SC-002 under 2s | pass (694 ms over 5,001 files) |
| Corpus gate | SC-003 30 samples, 95% | **pass (30 samples, 100%)** |

169 tests, all passing.

The corpus gate is the one that matters, and it is worth being clear about why: it
failed deliberately for most of Week 1, at six samples and then nine and then sixteen,
while every other check was already green. A parser that agrees with traces its author
invented proves nothing. Thirty real traces from seven ecosystems found eight defects
between them, and those defects are the actual output of this week's work - the passing
gate is just how we know the hunt is finished.

Week 3 remains the project's hard checkpoint: if the analysis view is not genuinely
useful before any agent is connected, stop and fix the analysis rather than proceed to
agent integration.
