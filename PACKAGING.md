# Packaging Backstory for Windows

What ships, what Windows does about it, and what is still unsolved. Every claim here was
measured on a standard (non-administrator) Windows 11 account, not inferred from
documentation.

## What ships

```
backstory.exe     6.9 MB   Native AOT, win-x64, self-contained
e_sqlite3.dll     1.9 MB   the SQLite engine
                  ────────
                  8.8 MB
```

**Two files, not one.** `dotnet publish -c Release -r win-x64` produces exactly these; no
`.pdb`, no loose `wwwroot/`, no runtime install, nothing to configure.

Week 4 added 0.4 MB to the executable: the agent runner, the wrapper, the solution view and the
third screen. Three new projects, and none of them brought a dependency — the growth is code.

### Why two, when the constitution says one binary

The constitution's "one binary" is a claim about the *product* — the desktop app and the
CLI are the same program sharing one core, not two things to install — and that remains
true. It is not a claim that the folder holds one file, and it should not be read as one.

`Microsoft.Data.Sqlite` binds to a native SQLite engine. `SQLitePCLRaw.lib.e_sqlite3`
ships that engine as a DLL for every platform and **provides no static library**, so there
is nothing for Native AOT to link in. Reaching a genuine single file would mean compiling
SQLite from source as part of the build, which introduces a C toolchain — a second
language and a second build system, against the same constitution's Technology
constraints, to save one file.

So: two files, shipped together, and the binary no longer pretends otherwise.

### If someone copies only the exe

They get a working analysis with no history. `CaseStore` catches the native-load failure
and reports it through `memory_unavailable`, which is already a declared field of the
analysis document:

```
(case memory unavailable, so this error was neither recalled nor recorded: the SQLite
library could not be loaded, so nothing was remembered from this run. Keep e_sqlite3.dll
beside backstory.exe.)
```

Frames, source windows, Git evidence, ranking and the brief all still work. Exit code 0.

Before this was handled, the same action produced an unhandled
`TypeInitializationException`, a stack trace printed by the product that exists to read
stack traces, and exit code 127 with nothing analysed. `PackagingTests` keeps the catch in
place.

## Privileges: Backstory never needs an administrator

Measured on this machine, as a standard user, with no URL reservation present:

| Prefix | Result |
|---|---|
| `http://127.0.0.1:7717/` | **binds** |
| `http://localhost:7717/` | **binds** |
| `http://+:7717/` | `HttpListenerException` 5 — Access is denied |
| `http://*:7717/` | `HttpListenerException` 5 — Access is denied |
| `http://0.0.0.0:7717/` | `HttpListenerException` 50 — not supported |

`HttpListener` on Windows is http.sys, a kernel driver, and http.sys grants a standard
user a **specific address literal** without a URL ACL. Only wildcards need
`netsh http add urlacl` or elevation.

**Backstory binds `127.0.0.1` and nothing else.** So there is no `netsh` step, no
elevation, no installer, and no "Access is denied" — and note that this is the *same*
decision as Principle III's loopback-only privacy guarantee. One choice, two reasons; if
anyone ever widens the binding for convenience, they lose both at once.

The manifest states `asInvoker` explicitly rather than inheriting it, so no
installer-detection heuristic can promote the process. It also declares `longPathAware`,
because Backstory resolves paths a stack trace handed it in repositories it did not lay
out, where 260 characters is not a limit anyone respected.

### The agent's process tree is held by a job object — on Windows

Week 4 runs the developer's agent as a child process, and AC-10 requires that stopping it takes the
whole tree with it inside a second. Two mechanisms, and they fail differently:

| Mechanism | Covers | Does not cover |
|---|---|---|
| `Process.Kill(entireProcessTree: true)` | Stop, and a graceful close | Backstory being **killed** — nobody is left to walk the tree |
| A job object with kill-on-close | Both, including a hard kill | Anything but Windows |

Backstory uses both. The job object is what makes "no orphan" a guarantee rather than a promise, and
it is Windows-only: `CreateJobObject` with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`, four `DllImport`
calls with blittable signatures so nothing needs `AllowUnsafeBlocks`.

**Verified by hard-killing Backstory mid-run**: `Stop-Process -Force` on the host, and a grandchild
two levels down died with it.

**On any other platform this is weaker**, and that is a real gap rather than a solved problem. The
fallback is the parent-driven kill alone, which covers Stop and does not cover Backstory being
killed. A Unix implementation would use a process group and a signal to its negated id; it is the
first thing to write when another platform ships. Feature 004's research R3 records the reasoning.

### Port selection

7717–7726, tried in order. A port already registered (error 183) moves to the next; a
permission refusal (error 5) stops immediately and says so, because trying nine more
addresses would report the wrong cause. Exhausting the range says another copy may be
running, and now carries the last refusal with it.

## SmartScreen and Defender: the honest position

**A downloaded, unsigned `backstory.exe` will show "Windows protected your PC".** Nothing
in the build fixes that. Not the manifest, not the version resource, not any publish flag.
It is worth being blunt about, because it is the one item in this document that cannot be
closed by editing the repository.

Microsoft Defender SmartScreen decides on **reputation**, which is keyed to an
Authenticode signature. An unsigned binary has no identity to accumulate reputation
against, so every new build is a stranger.

| Option | Effect | Cost |
|---|---|---|
| Do nothing | Warning on every download, for every user, indefinitely | £0 |
| **OV code-signing certificate** | Warning until the signed identity accumulates downloads; then it clears for all future builds | ~£200–400/yr, plus identity verification |
| **EV code-signing certificate** | Reputation effectively immediate; hardware token required | ~£400–700/yr |

Signing is a release step, not a build setting:

```powershell
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 `
              /f backstory.pfx /p <password> dist\backstory-win-x64\backstory.exe
```

Sign **both** files — an unsigned DLL beside a signed exe is its own smell — and always
timestamp, or signatures expire with the certificate.

Two things that are *not* solutions, and are worth naming so nobody spends a day on them:

- **Metadata and manifests.** They change what the prompt *says*, not whether it appears.
  Backstory sets them anyway, because a blank publisher is what a cautious person deletes.
- **Zipping it.** The Mark of the Web propagates into archives on extraction.

### What a user can do today, unsigned

Right-click the file → Properties → **Unblock**, or:

```powershell
Unblock-File .\backstory.exe, .\e_sqlite3.dll
```

That clears the Mark of the Web for those files. It is a reasonable instruction for a
developer tool distributed to developers, and an unreasonable one for anything wider.

### Defender false positives

Native AOT binaries are unsigned native code that allocates and writes executable memory,
which is the shape of things Defender is suspicious of. If a build is quarantined, submit
it at <https://www.microsoft.com/wdsi/filesubmission> — turnaround is usually a day or
two, and a signed binary is far less likely to be flagged in the first place.

## First run

No account, no configuration file, no service. `backstory serve` prints a URL and the
developer opens it; **Backstory does not launch a browser**, because that is a process
spawn and Principle VI names the only executions permitted.

The host exits when no heartbeat has arrived for twenty seconds, so closing the tab ends
the process and nothing is left running. There is nothing to uninstall: delete the folder,
and optionally `%APPDATA%\backstory\cases.db`, which is the only file Backstory writes
outside a project.

## Not yet done

- **Code signing.** The one item above that a certificate, and only a certificate, closes.
- **No packet capture has been run** (SC-010 / T064). The bans, the loopback binding and
  `UiAssetTests` all say nothing leaves the machine; the observation itself is outstanding.
- **`win-x64` only.** No `win-arm64` build, so Windows on ARM runs it under emulation.
