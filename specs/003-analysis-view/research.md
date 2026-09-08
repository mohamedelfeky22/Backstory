# Research: The Analysis View

**Date**: 2026-09-08 | **Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

Seven decisions. The first was measured rather than argued, because it is the foundation everything
else sits on and because guessing at a 7 MB difference would have been guessing.

---

## R1 — How the local interface is served

**Decision**: `System.Net.HttpListener`, in a new `Backstory.Ui` project, bound to `127.0.0.1`.

**Measured**, by publishing both candidates Native AOT inside this repository so they inherited
`Directory.Build.props` — `TreatWarningsAsErrors`, `IsAotCompatible`, the NuGet audit settings and
the ban list. The Week 2 AOT spike lived outside the repo and so never inherited the audit that
would have caught a package advisory; that mistake is not repeated here.

| | Kestrel (`CreateSlimBuilder`) | `HttpListener` |
|---|---|---|
| Published binary | **9,740 KB** | **2,412 KB** |
| Cold start to listening, median of 8 | 160 ms | 124 ms |
| Idle working set | 20.1 MB | 10.0 MB |
| AOT publish | clean, no IL warnings | clean, no IL warnings |

**Rationale**: both fit every budget with room to spare — the constraint is 2 seconds of cold start
and 200 MB idle, and the worst of these is 160 ms and 20 MB. So the budgets do not decide it, and
size does. Kestrel costs **+7.3 MB** on a binary that is currently 5.3 MB: more than doubling it, to
buy routing, dependency injection, a middleware pipeline and a configuration system for a surface of
five static files and eight local endpoints with one user and no concurrency.

Build Spec Section 11 rejected .NET outright because it "costs startup time and install size", and
Native AOT is the whole answer to that objection. Spending 7 MB of that answer on a web framework
whose features Principle IX forbids us from growing into is the wrong trade. Principle IX also cuts
directly: the reason to take Kestrel is that it scales to a surface we are not allowed to build.

**Alternatives considered**:

- **Kestrel via `WebApplication.CreateSlimBuilder`** — the documented AOT path, better ergonomics,
  minimal-API routing with a source generator. Rejected on size alone. Worth revisiting only if the
  interface ever needs something HttpListener genuinely cannot do.
- **A raw `TcpListener` with hand-written HTTP** — smaller still, and a bad idea. Parsing HTTP by
  hand is a security surface, and `Socket` is banned for a reason worth keeping.

**Two costs accepted with the decision:**

1. **No ephemeral port.** Kestrel accepts port 0 and reports what it got; `HttpListener` needs a
   concrete prefix. The host will try a small fixed range and report if every port is taken.
2. **Cross-platform exposure.** On Windows this is http.sys, which is heavily exercised; on Linux
   and macOS it is a managed implementation that sees less traffic. Week 3 targets this developer's
   platform, and distribution beyond it is a later concern — but this is the risk to remember if
   another platform behaves oddly.

**Confirmed empirically**: a `http://127.0.0.1:<port>/` prefix binds without administrator rights.
No URL ACL registration step is needed, so nothing about first run requires elevation.

---

## R2 — Reaching the interface from a browser

**Decision**: print the URL. Backstory does not launch a browser in Week 3.

**Rationale**: launching a browser is starting a process, and Principle VI is explicit — *"The only
permitted command executions are read-only Git queries and the configured agent subprocess of
Principle V."* A browser is neither. Auto-opening would need a constitutional amendment, and this is
exactly the quiet widening the ban-list discipline exists to prevent.

It also costs little. `backstory` prints `→ http://127.0.0.1:7717/` and the developer clicks it in
their terminal, which is how Vite, Storybook and half the tools already on their machine behave.
AC-1's 45-second budget survives a click comfortably.

**Alternatives considered**: amend Principle VI to permit opening the local interface. Defensible —
opening a URL is not executing arbitrary code, and the constitution could say so precisely. It is
just not a decision to slip into an implementation plan. Recorded as a question for the user, to be
decided deliberately or not at all.

---

## R3 — Who may talk to the interface

**Decision**: four independent checks, all cheap.

1. **Bind loopback only.** `127.0.0.1`, never `0.0.0.0`. Nothing off the machine can reach it.
2. **A per-session token.** 256 bits from a cryptographic RNG, generated at startup, never written
   to disk, gone when the process exits. Served in the HTML as a `<meta>` element; every API request
   must carry it. The same-origin policy stops another page from reading it.
3. **Origin and `Sec-Fetch-Site` checks.** Reject any request whose `Origin` is not this exact
   loopback origin, and any cross-site fetch. This is what stops a page open in the developer's
   browser from driving the interface.
4. **A strict Content-Security-Policy.** `default-src 'none'; script-src 'self'; style-src 'self';
   img-src 'self' data:; connect-src 'self'; form-action 'none'; frame-ancestors 'none'`.

**Rationale**: loopback is not a security boundary on its own. Any web page the developer has open
can issue requests to `127.0.0.1`, and this particular port reads arbitrary files from disk — so a
malicious page that could drive it would be reading the developer's source. The token defeats the
blind case, the origin check defeats the rest, and the CSP is the third line: it also enforces
FR-031 *in the browser*, since a page that cannot reach any other origin cannot leak anything even
if something got past the first two.

**Alternatives considered**: token only (weaker against a same-origin XSS), or origin checks only
(weaker against a non-browser process on the machine). They defend different attackers, so both.

---

## R4 — Rendering captured text without executing it

**Decision**: build DOM nodes and assign `textContent`. `innerHTML` appears nowhere in the front-end
source, and a test asserts that.

**Rationale**: Week 2 established that captured content is data and never instruction, aimed at an
agent reading Markdown. A screen is the same rule with a second reading: it is also never *markup*.
A stack trace carrying `<img src=x onerror=...>`, a commit message carrying a script tag, an author
name carrying either — all of it now arrives somewhere that could act on it.

`textContent` is not a sanitiser and does not need to be: it does not parse. There is no escaping to
get subtly wrong, no allowlist to fall behind, and the CSP of R3 catches anything that somehow
became markup anyway. A grep-level test for `innerHTML` is a blunt instrument and exactly the right
one here — the failure it prevents is someone reaching for the convenient thing.

**Alternatives considered**: sanitise with a library (a dependency, a build step, and an allowlist
that ages), or escape on the server (correct until one call site forgets).

**Terminal control sequences** are stripped server-side, in the existing capture stage, not in the
browser. Test-runner output is full of ANSI colour codes; they are not markup and not text, and the
place that already normalises captured input is the place to remove them.

---

## R5 — Syntax highlighting

**Decision**: vendor `highlight.js` — core plus the grammars for the reference language and the
corpus fallback languages — pinned by version, with its licence, checked into the repository.

**Rationale**: Build Spec Section 11 says the highlighter and the diff renderer "carry most of the
visual quality of the product", and it is right. C# is genuinely awkward to tokenise: verbatim
strings, interpolated strings with nested expressions, raw string literals and generics all defeat
the obvious regex approach, and a hand-rolled highlighter that mis-colours a raw string literal in
the demo is worse than none. This is the one place where reinventing is the expensive option.

Vendoring rather than a package reference keeps the no-build-step decision intact: the file is
served as an embedded resource like every other asset. Pinned and checked in, it is auditable, it
cannot change under us, and it needs no network at build time or run time.

**Alternatives considered**:

- **Hand-written tokeniser** — no dependency at all, ~150 lines, and visibly worse on real C#.
  Recorded as the fallback if vendoring is unacceptable.
- **Prism.js** — smaller core, but its C# grammar is weaker on exactly the constructs above.
- **Shiki** — best output by a distance, and it wants WASM and megabytes of grammars.

### R5 revised during implementation — the fallback was taken

**What shipped**: the hand-written tokeniser, in `wwwroot/render/highlight.js`. Nothing is vendored
and `wwwroot/vendor/` does not exist.

The difficulty argument above was not wrong and is not withdrawn: the shipped highlighter handles
comments, strings (verbatim, raw and interpolated delimiters), numbers and keywords line by line,
and it will under-colour something exotic. A block comment spanning lines is coloured only where its
delimiters sit.

What changed is which cost was judged larger. A 35 KB minified blob cannot be read, and it would
have sat in **the one module that renders untrusted source**. This is a repository whose ban lists,
subprocess allowlist and untrusted-content boundary all exist so that a reader can answer "what can
this program do?" by reading it — and an unreviewable dependency at exactly that point would have
been the weakest link in that chain by a distance. `UiAssetTests` asserts no asset references another
origin; that assertion is worth more when every asset is one somebody has read.

The trade is stated in the module's own header so the next reader meets it there rather than here.
`RenderSafetyTests.TheHighlighterEmitsNodesRatherThanMarkup` holds the property that actually
matters: it emits text nodes and spans, never markup, so a mis-coloured token is a cosmetic defect
and cannot become an executable one.

---

## R6 — Rendering the diff

**Decision**: write it. The analysis already produces unified diff text; rendering it is splitting on
lines and classifying each as context, addition, removal or hunk header.

**Rationale**: this is a small, well-understood transformation over data we already have in the
shape we need, and every diff library worth taking would first want to *produce* a diff — which
Git already did, more accurately than a JavaScript implementation would. Taking a dependency to
render text we already hold in the right format is paying for the part we do not need.

**Alternatives considered**: `diff2html` and friends. All of them expect to own diff generation, all
of them are a build step or a vendored blob larger than the code they replace.

---

## R7 — What the browser is served

**Decision**: the analysis document already defined by feature 001 and extended by 002 —
`contracts/analysis-output.schema.json`, `schema_version: 2` — unchanged. The interface adds
endpoints for things the document does not carry (the project list, recent cases, the folder
chooser) but no new shape for the analysis itself.

**Rationale**: there is exactly one description of an analysis, it has a published schema, and a
test loads that schema and evaluates real documents against it. A second view-model shaped for the
browser would be a second thing to keep in step, and the first time they diverged the schema test
would still pass while the screen showed something else.

It also means the JSON a developer sees from `backstory --json` is byte-for-byte the JSON the screen
renders, which makes the interface falsifiable in the same way the analysis is: they can check.

**Consequence to accept**: the document carries absolute paths and full source windows, so it is
larger than a purpose-built payload. On loopback, for one user, that is not a cost worth optimising
before it is measured.

---

## What this changes about the ban lists

The spike surfaced something worth fixing regardless of which host was chosen: **nothing in the
current ban lists stops any project opening a listener.** `HttpClient`, `Socket`, `TcpClient`,
`WebClient`, `WebRequest` and `Dns` are banned; `System.Net.HttpListener` is not, and the
`ListenerSpike` compiled clean under the default list. The guarantee reads stronger than it is.

So Week 3 both narrows and *tightens*:

| List | Used by | Relaxes | Adds |
|---|---|---|---|
| `BannedSymbols.txt` | most projects | — | bans `HttpListener` |
| `BannedSymbols.Ui.txt` | `Backstory.Ui` only | `HttpListener` | keeps every outbound ban |

`Backstory.Ui` may listen. Nothing may dial out — the outbound bans stay in every list, including
the new one, because Principle III admits no exception and listening is not dialling.
