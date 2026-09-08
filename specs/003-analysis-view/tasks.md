# Tasks: The Analysis View

**Input**: Design documents from `/specs/003-analysis-view/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/](./contracts/)

**Tests**: **Included and mandatory.** Two of this week's surfaces cannot be reviewed into
correctness. Who may talk to the host is a security property, and whether captured text can act is
the untrusted-content boundary read a second way — both need a test that fails when someone reaches
for the convenient thing.

**Architecture and style**: Every task is bound by [`CLAUDE.md`](../../CLAUDE.md). Three rules carry
more weight than usual this week:

- **No new interfaces.** The codebase has none of its own. A host, a guard and five handlers are
  concrete types calling concrete types.
- **The Dependency Rule stays compiler-enforced.** `Backstory.Ui` is a delivery-layer sibling of
  `Backstory.Cli`; nothing inner references it.
- **The front end has no build step.** Plain HTML, CSS and ES modules, embedded as resources.
  `dotnet publish` remains the whole build, and a `package.json` appearing anywhere is a defect.

**Organization**: Grouped by user story so each is independently implementable and testable.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies)
- **[Story]**: US1 paste-to-analysis · US2 choosing a project · US3 checking the parse · US4 privacy and redaction · US5 recent cases

## Path Conventions

One new project, `src/Backstory.Ui/`, with the front end embedded under its `wwwroot/`. Tests in
`tests/Backstory.Tests/`. Requirement identifiers `FR-0xx` and `SC-0xx` refer to **this feature's**
spec, not Week 1's or Week 2's.

---

## Phase 1: Setup — the project, and a ban that tightens as it narrows

**Purpose**: Create `Backstory.Ui`, wire the Dependency Rule, and close the listener hole the spike
found before writing anything that listens.

- [X] T001 Create `src/Backstory.Ui` referencing `Backstory.Analysis`, `Backstory.Memory` and `Backstory.Brief`, and add it to `Backstory.slnx`
- [X] T002 Reference `Backstory.Ui` from `src/Backstory.Cli` and `tests/Backstory.Tests`, keeping every arrow pointing inward and nothing inner pointing out
- [X] T003 **Tighten** the default ban list: add `T:System.Net.HttpListener` and `T:System.Net.HttpListenerContext` to `BannedSymbols.txt` and to the `Git`, `Writer` and `Cli` lists. **Nothing stops any project opening a listener today** — the research spike compiled clean under the default list, so the guarantee currently reads stronger than it is
- [X] T004 Narrow it for one project: `BannedSymbols.Ui.txt` permitting `HttpListener` and keeping every outbound ban — `HttpClient`, `Socket`, `TcpClient`, `WebClient`, `WebRequest`, `Dns` — because Principle III admits no exception and listening is not dialling. Select it in `Directory.Build.targets` under `BackstoryUiProject`
- [X] T005 Extend `tests/Backstory.Tests/BanNarrowingTests.cs`: `HttpListener` appears in exactly one project, every list still bans every outbound type, and `BannedSymbols.Ui.txt` is not silently the default list
- [X] T006 [P] Verify Native AOT still publishes with the new project referenced, and record the binary size delta against the 5.3 MB baseline

**Checkpoint**: the solution builds, the Dependency Rule holds, and exactly one project may listen.

---

## Phase 2: Foundational — the host, and who is allowed to talk to it

**Purpose**: Everything every story needs. This phase is the security surface of the week.

**⚠️ CRITICAL**: No story work begins until the guard is written and tested. A loopback port that
reads a developer's source is not something to secure afterwards.

- [X] T007 `src/Backstory.Ui/SessionToken.cs`: 256 bits from a cryptographic RNG at startup, held in memory, never written to disk and never logged. A constant-time comparison, because a token check that leaks timing is a token check that can be guessed
- [X] T008 `src/Backstory.Ui/LocalHost.cs`: bind `http://127.0.0.1:<port>/` — loopback only, never `0.0.0.0`. `HttpListener` needs a concrete port, so try a small fixed range and report plainly when every one is taken
- [X] T009 `src/Backstory.Ui/RequestGuard.cs`: the five checks of [contracts/ui-api.md](./contracts/ui-api.md) — method, `Host`, `Origin`, `Sec-Fetch-Site`, session token. A refusal discloses nothing beyond its status code
- [X] T010 `src/Backstory.Ui/ResponseWriter.cs`: status, JSON and asset bodies, and the security headers on **every** response — the CSP of the contract, `nosniff`, `no-referrer`, `no-store`
- [X] T011 `src/Backstory.Ui/StaticAssets.cs`: embedded-resource lookup by a fixed name table and content types by extension. The request path is **matched against the table, never joined to a directory** — that is what makes traversal impossible rather than merely guarded against
- [X] T012 `src/Backstory.Ui/Router.cs`: path and method to handler, by `switch`. No framework, no registry, no attribute scanning — the last of those is reflection and AOT forbids it
- [X] T013 `tests/Backstory.Tests/RequestGuardTests.cs`: a foreign `Origin` is refused, a cross-site `Sec-Fetch-Site` is refused, a wrong token is refused, a missing token is refused, and the interface's own request is allowed. **This is the test that stops a page in the developer's browser driving a program that reads their source**
- [X] T014 [P] `tests/Backstory.Tests/LocalHostTests.cs`: binds loopback only and is unreachable on the machine's real address; picks another port when the first is taken; reports honestly when none are free
- [X] T015 [P] `tests/Backstory.Tests/UiAssetTests.cs`: every asset the front end references is embedded; no asset references an external URL; the CSP header is present on every response; no request path can escape the name table
- [X] T016 `src/Backstory.Ui/HostLifetime.cs` and `POST /api/heartbeat`: the host exits when no client has been present for the grace period. **This exists solely to satisfy Principle IV** — without it the obvious implementation runs until killed, which is a daemon by another name. It is not an optimisation and must not be removed as one
- [X] T017 `src/Backstory.Cli/Program.cs`: a `serve` mode that starts the host and prints the URL. **It does not launch a browser** — that is a process spawn, and Principle VI names the only two that are permitted (research R2)
- [X] T018 [P] `tests/Backstory.Tests/HostLifetimeTests.cs`: the host exits after the grace period with no heartbeat, and stays up while heartbeats arrive

**Checkpoint**: the host serves a page, refuses everyone else, and stops when nobody is looking.

---

## Phase 3: User Story 1 — Paste an error and see my own code (Priority: P1) 🎯 MVP

**Goal**: The moment Build Spec Section 3.3 calls the product demo.

**Independent test**: with a project selected, paste a real trace with an uncommitted edit to the
failing line and confirm the analysis appears with no further action, the failing line marked and
the diff prominent.

- [X] T019 [US1] `src/Backstory.Ui/Handlers/AnalyzeHandler.cs`: `POST /api/analyze` runs `AnalysisPipeline.Run` against the current project and returns **the analysis document as published**, `schema_version: 2` — the same bytes `backstory --json` prints, not a browser-shaped variant (research R7)
- [X] T020 [US1] The clock is read once **per request**, here, and passed inward as `AnalysisOptions.Now`. *(Corrected during Phase 1: this task originally said `Backstory.Ui` must not be able to read a clock, which is wrong — `Backstory.Ui` is a delivery layer, and a host that read the clock once at startup would report every recency as of launch. The rule that actually matters is "read at the edge, once per operation, passed inward", so the clock is permitted in the two delivery projects and banned in the other eight. `BanNarrowingTests` changes from "only the CLI" to "only delivery".)*
- [X] T021 [P] [US1] `src/Backstory.Ui/wwwroot/index.html`: the shell, dark by default, with the session token in a `<meta>` element and no inline script — the CSP forbids inline execution, which is the point
- [X] T022 [P] [US1] `src/Backstory.Ui/wwwroot/app.css`: the dark theme, the two screens, and a layout that stays readable in a narrow window beside an editor
- [X] T023 [US1] `src/Backstory.Ui/wwwroot/render/text.js`: **the only place captured text becomes a DOM node.** `textContent`, never `innerHTML`. Every other renderer goes through it
- [X] T024 [US1] `src/Backstory.Ui/wwwroot/app.js`: screen state, `fetch` with the session token, and the paste handler that starts an analysis with no submit button (FR-007)
- [X] T025 [US1] `src/Backstory.Ui/wwwroot/render/analysis.js`: the document to a single scrollable page in fixed order — error, suspects, code, git, raw. Never tabs (FR-011)
- [X] T026 [US1] `src/Backstory.Ui/wwwroot/render/suspects.js`: the ranked list, each suspect's signals as labelled chips, top suspect expanded by default (FR-013, FR-014)
- [X] T027 [US1] `src/Backstory.Ui/wwwroot/render/source.js`: the source window with the failing line visually distinguished, read-only, with line numbers (FR-015, FR-016)
- [X] T028 [US1] Vendor `highlight.js` core plus the reference language and corpus fallback grammars into `wwwroot/vendor/`, pinned by version with its licence file, and wire it into `source.js` (research R5)
- [X] T029 [US1] `src/Backstory.Ui/wwwroot/render/diff.js`: unified diff to DOM — context, addition, removal, hunk header — written against the diff the analysis already produces (research R6)
- [X] T030 [US1] `src/Backstory.Ui/wwwroot/render/git.js`: blame for the failing line, recent commits, and the uncommitted diff **rendered more prominently than the rest** (FR-018, FR-019). Section 7.3 says the diff is often the entire answer
- [X] T031 [US1] The primary action pinned to the viewport (FR-022). With no agent it is **Copy brief**, backed by `POST /api/brief` — Section 6.5's answer, and a genuinely useful action rather than a dead button
- [X] T032 [US1] A progress state between paste and analysis, and a newer paste superseding one in flight (FR-009, FR-010)
- [X] T033 [US1] `tests/Backstory.Tests/UiContractTests.cs`: `POST /api/analyze` returns a document that **validates against `analysis-output.schema.json`**, loaded from disk, exactly as the CLI's output does

**Checkpoint**: the demo works end to end. This alone is a viable product.

---

## Phase 4: User Story 2 — Choose the project this error came from (Priority: P2)

**Goal**: AC-1 — from a cold start to a focused paste area in under 45 seconds, no account, no
hand-written config.

- [X] T034 [US2] `src/Backstory.Memory/CaseStore.cs`: `ListProjects()`, ordered by last use. Read-only; no new writes
- [X] T035 [US2] `src/Backstory.Ui/Handlers/ProjectsHandler.cs`: `GET /api/projects` and `POST /api/projects`, the latter running detection and returning FR-002's confirmation in structured form
- [X] T036 [US2] `src/Backstory.Ui/Handlers/BrowseHandler.cs`: `GET /api/browse` listing **directory names only** — no sizes, no contents, no file reads. A browser cannot hand a page an absolute path, which is why this exists at all
- [X] T037 [US2] Bound what `BrowseHandler` may report and make the bound a test, not a comment. It is the one endpoint that reaches outside the chosen project by design
- [X] T038 [P] [US2] `src/Backstory.Ui/wwwroot/chooser.js`: the folder chooser, and the one-line detection confirmation
- [X] T039 [US2] Reopen on the last used project with no prompt (FR-003), and switch projects in one action (FR-004)
- [X] T040 [US2] State plainly why a folder cannot be used, on the same screen, and allow another choice without restarting (FR-005)
- [X] T041 [P] [US2] `tests/Backstory.Tests/BrowseHandlerTests.cs`: lists directories, never file contents; refuses a traversal attempt; degrades on an unreadable directory rather than failing the request

**Checkpoint**: a developer with no history reaches a paste area without touching a config file.

---

## Phase 5: User Story 3 — Check what was parsed against what I gave you (Priority: P3)

**Goal**: Principle VII on screen. An analysis a developer cannot check is one they must trust.

- [X] T042 [US3] Render the raw captured text, collapsed by default, on the same page (FR-020)
- [X] T043 [US3] Collapse framework frames behind a disclosure; the developer's own frames are visible without interaction (FR-017)
- [X] T044 [US3] Render each unresolved frame with its stated reason (FR-021)
- [X] T045 [US3] Render every cap that fired **where the missing content would have been**, not in a footer — a notice nobody reads is a silent truncation with extra steps
- [X] T046 [US3] Render unavailable Git evidence with the reason the analysis gave, never an empty section
- [X] T047 [P] [US3] `tests/Backstory.Tests/RenderNoticeTests.cs`: every absence the document can carry has a rendering, so a new `CapKind` cannot appear on screen as nothing

**Checkpoint**: every claim on the screen can be checked, and every absence explains itself.

---

## Phase 6: User Story 4 — See that nothing left my machine (Priority: P4)

**Goal**: Principles III and VIII made visible, and the security work the browser makes necessary.

- [X] T048 [US4] The privacy indicator, visible at all times, reading Local only (FR-028)
- [X] T049 [US4] Render redacted values as visible masked chips naming the kind withheld, never a gap (FR-029), and state the count including when it is zero (FR-030)
- [X] T050 [US4] Strip terminal control sequences server-side, in the existing capture stage — test-runner output is full of ANSI codes and they are neither markup nor text (FR-027)
- [X] T051 [US4] `tests/Backstory.Tests/RenderSafetyTests.cs`: **`innerHTML` appears nowhere in `wwwroot/`.** A blunt grep-level assertion, and exactly the right instrument: the failure it prevents is someone reaching for the convenient thing
- [X] T052 [US4] `tests/Backstory.Tests/RenderSafetyTests.cs`: captured text containing a script tag, an event-handler attribute and a styled element renders as characters — asserted for pasted text, source, a commit message, an author name and a file path, because all five reach the screen
- [X] T053 [P] [US4] Assert no response, and no asset, references any origin but this one (FR-031)

**Checkpoint**: captured text cannot act, and the developer can see what was withheld.

---

## Phase 7: User Story 5 — Come back to an error I saw earlier (Priority: P5)

**Goal**: the Week 2 store, visible to a person for the first time.

- [X] T054 [US5] `src/Backstory.Memory/CaseStore.cs`: `ListRecentCases(projectRoot, limit)` and `FindCase(projectRoot, caseId)`, both scoped to the project — a case from another project is unreachable, for the same reason `FindPrior` is scoped
- [X] T055 [US5] `src/Backstory.Ui/Handlers/CasesHandler.cs`: `GET /api/cases` and `GET /api/cases/{id}`, the latter **re-analysing** the stored input against the project as it is now. A case from another project is a `404`, not a `403`
- [X] T056 [P] [US5] `src/Backstory.Ui/wwwroot/input.js`: the recent-cases list — error type, when, whether solved — and no list at all when there are none (FR-023, FR-025)
- [X] T057 [US5] Escape returns to the input screen (FR-036)
- [X] T058 [P] [US5] `tests/Backstory.Tests/CasesHandlerTests.cs`: a case from another project is not reachable; an absent case is a `404`; the list is absent rather than empty

**Checkpoint**: a developer can return to yesterday's error.

---

## Phase 8: Polish, and the gates that decide whether Week 3 is done

- [X] T059 No modal dialog anywhere in the main flow (FR-035), and the analysis is one scrollable page (SC-013)
- [X] T060 [P] Handle the edge cases the spec lists: a paste that is not an error, a paste far larger than a trace, a source line thousands of characters long, non-Latin text, a narrow window
- [X] T061 [P] Accept a dragged text file as an alternative to a paste (FR-008)
- [X] T062 Measure cold start to a usable paste area against the 2-second budget (SC-011), and idle working set against 200 MB (SC-012)
- [X] T063 Measure paste to analysis on screen against the 2-second budget (SC-002). The headless analysis already meets it; this asserts the interface does not spend it
- [ ] T064 [P] Verify no network request across a full session with a packet capture, loopback included (SC-010)
- [X] T065 [P] Verify no process survives closing the tab and the grace period (SC-016) — Principle IV, and the thing most likely to be quietly broken later
- [X] T066 Re-verify Native AOT publish end to end: serve mode, the demo, the brief, and the store through the native binary
- [X] T067 [P] Update `CLAUDE.md` for Week 3: the new project, the tightened and narrowed listener ban, the no-build-step front end, and `textContent` as a rule rather than a habit
- [ ] T068 Run the full `quickstart.md` validation, all eleven scenarios, and record the result

### The checkpoint

- [ ] T069 **Answer the Week 3 question**: is the analysis view genuinely useful before any agent is connected? Not a test — a working day of real failures. Record the answer, the date, and what it was based on, in `quickstart.md`

**Passing** means Week 4 begins. **Failing** means the analysis is what to fix, not the screen and
not by adding an agent — the Build Spec puts the checkpoint here precisely because an agent makes a
weak analysis harder to see rather than better.

---

## Dependencies

```
Phase 1 (setup)
   └── Phase 2 (host + guard)          ← blocks everything; security surface
          ├── Phase 3 US1  🎯 MVP      ← the demo; viable alone
          │      └── Phase 5 US3       ← renders absences US1 leaves visible
          │      └── Phase 6 US4       ← renders masking US1 displays
          ├── Phase 4 US2              ← independent of US1 once the host exists
          └── Phase 7 US5              ← needs US1's renderer to show a case
                 └── Phase 8 (gates)
```

US2 and US1 are independent after Phase 2: a project can be chosen with no analysis on screen, and
an analysis can be rendered for a project chosen by other means. US3, US4 and US5 all extend the
page US1 builds.

## Parallel opportunities

- **Phase 1**: T006 alongside T003–T005.
- **Phase 2**: T014, T015 and T018 in parallel once their subjects exist.
- **Phase 3**: T021 and T022 immediately; the `render/*.js` modules are separate files and mostly
  parallel once T023 exists, since all of them go through it.
- **Phase 4**: T038 and T041 alongside the handlers.
- **Phase 8**: T060, T061, T064, T065 and T067 are all independent.

## Implementation strategy

**MVP is Phase 1 → 2 → 3.** That is the demo, and the demo is the week. Everything after it makes
the screen honest, navigable and safe to look at, but a developer could use Phase 3 alone and get
the thing the product exists for.

Do not start Phase 3 before Phase 2's guard is tested. The host reads a developer's source and
answers on a port any page in their browser can address; that is not a property to add afterwards.

---

## Implementation record — 2026-09-08

Everything above is done except **T064**, **T068** and **T069**, which are left open deliberately.

**Deviations, each recorded where it belongs:**

- **T028 — `highlight.js` was not vendored.** A hand-written tokeniser shipped instead, in
  `wwwroot/render/highlight.js`. R5's difficulty argument stands; what changed is that an
  unreviewable 35 KB blob in the one module rendering untrusted source was judged the larger cost in
  a repository built so a reader can answer "what can this program do?" by reading it. Written up in
  [research.md](./research.md) under *R5 revised during implementation*.
- **T045 was widened into `render/notices.js`.** A placement table maps every `CapKind` to the
  section where its missing content would have been, with a safety net for any kind nobody has
  placed — so a new cap appears in the wrong place rather than not at all. `RenderNoticeTests`
  asserts the table stays exhaustive.
- **T054 deduplicates.** `ListRecentCases` returns one row per distinct error carrying the count of
  the rest, rather than one row per occurrence. The store keeps every occurrence; a developer
  chasing one recurring failure should not open the input screen to the same error eight times — and
  the ×N chip the front end already drew was claiming this all along.
- **An enabling refactor the plan did not name.** The guard and the handlers were shaped around
  `HttpListener` types, which no test can construct — the test project is banned from listening.
  `RequestGuard` now reads a `RequestFacts` value and handlers return a `HandlerResponse`, leaving
  `Router` as the only place HTTP is spoken. Without it T013, T033, T041 and T058 could not have
  been written at all.

**Two bugs the tests found, neither visible in review:**

- `LocalHost` never fell back to a second port. A failed `Start` disposes `HttpListener` from the
  inside, so the next attempt threw `ObjectDisposedException` past a `catch` naming only
  `HttpListenerException`. A developer with a stale copy running got a stack trace instead of a
  window. Found by T014's port-exhaustion case.
- Historical rows in the developer's real case store, written by tests from before `StorePath` was
  threaded through the suite. `AnalysisOptions.IncludeMemory` defaults to true and `StorePath` to
  null, so forgetting one property writes to the user's home directory and the test still passes.
  `StoreIsolationTests` now catches it. The current suite is clean; the existing rows are the
  developer's data and were left alone.

**Left open:**

- **T064** — no packet capture was run. The bans, the loopback binding and `UiAssetTests` all say
  nothing leaves the machine; SC-010 asks for the observation, and it has not been made.
- **T068** — nine of the eleven scenarios were run against the published binary and recorded in
  [quickstart.md](./quickstart.md). **Scenario 5 was not completed in a browser**: Chrome would not
  load `http://127.0.0.1:7717/` from the environment this was run in while `curl` got 200 from the
  same address, most likely a site permission rather than a product defect. It is verified at the
  protocol level and by `RenderSafetyTests`, and unverified in the one place that decides it.
  Scenario 5 and Scenario 6 are the non-negotiable pair; Scenario 6 passes.
- **T069** — **the checkpoint is unanswered, and cannot be answered here.** It asks whether the
  analysis view is genuinely useful before any agent is connected, and the Build Spec is explicit
  that the answer comes from a working day of real failures. Recording a pass on the strength of one
  scripted session would be the exact claim the checkpoint exists to prevent.

**Week 4 does not begin until T069 is answered by the developer.**


---

## Phase 9: Convergence

Appended by `/speckit-converge` on 2026-09-08, after `/speckit-implement`. Each item traces to the
artifact that asks for it. Ordered by severity.

- [X] T070 Render the developer's previously used projects in the chooser, from the list `GET /api/projects` already returns, so switching between them is a single action rather than a walk down the folder tree from a drive root per FR-004, US2/AC5 (missing)
- [X] T071 Record the chosen project when it is chosen, so it is remembered and reopened before any analysis has been run against it — `ProjectsHandler.Choose` writes nothing today and `ListProjects` derives `last_used` from `MAX(cases.created_at)`, so a project chosen and not yet pasted into is neither listed nor reopened per FR-003, US2/AC4 (partial)
- [X] T072 Render redaction markers in source windows and diffs as the visible masked chips used everywhere else — `render/source.js` and `render/diff.js` pass already-redacted text straight to the highlighter, so `[redacted: kind]` appears as literal characters rather than a chip per Constitution VII / FR-029 (partial)
- [X] T073 Reconcile `contracts/ui-api.md` with the shipped asset table: it documents `GET /vendor/*`, and R5 was revised during implementation to a written highlighter, so no vendor asset exists or is served per contracts/ui-api.md (contradicts)
- [X] T074 Send `case_id` to `POST /api/brief` when the analysis on screen came from a stored case — `app.js` posts `state.lastText`, which for a reopened case is the redacted `raw_input`, so the brief is composed from redacted text when the endpoint already accepts the case id for exactly this reason per contracts/ui-api.md, FR-024 (partial)
- [X] T075 [P] Include `is_git_working_tree` on the entries of `GET /api/projects`, which the contract shows and `ProjectsHandler.Append(ProjectSummary)` passes as null so the field is omitted from every listed project per contracts/ui-api.md (partial)
- [X] T076 [P] Bound a dragged file by size and reject one that is not text — the drop handler in `wwwroot/input.js` calls `file.text()` on whatever it is given per spec Edge Cases (missing)
- [X] T077 [P] Verify and handle the narrow window, with the application beside an editor rather than filling a screen: `app.css` carries no `@media` rule and nothing records that the case was checked per spec Edge Cases (partial)

### Already tracked, not restated here

**T064**, **T068** and **T069** remain open in Phase 8 and are still unmet. They are not repeated as
convergence tasks: T064 needs a packet capture, T068 needs Scenario 5 completed in a browser, and
T069 is the Week 3 checkpoint — a working day of real failures, which no implementation pass can
produce.


---

## Phase 10: Convergence

Appended by `/speckit-converge` on 2026-09-08, after the Phase 9 implement pass. All three findings
are documentation trailing the schema change that closed T071 — the column is right, the artifacts
describing it are stale.

- [X] T078 Add `last_used_at TEXT` to `specs/002-git-ranking-brief/contracts/store-schema.sql`, which no longer matches `StoreSchema.Ddl` — CLAUDE.md's rule that a field added to a document means editing its schema file in the same change was not honoured for the store per 002 contracts/store-schema.sql (contradicts)
- [X] T079 Reconcile `data-model.md` with the shipped schema: "adds no persistent entity and changes no table" is the headline of that document and is now false, because FR-003 needed a project remembered at the moment it was chosen and `MAX(cases.created_at)` cannot answer for a project nothing has been analysed in per 003 data-model.md (contradicts)
- [X] T080 [P] Align `FindCase(projectRoot, caseId)` in the data model with the implemented `FindCaseInput(projectRoot, caseId)` — same scoping and same purpose, different name per 003 data-model.md (partial)

### Still open from earlier phases

**T064**, **T068** and **T069** remain unmet and are not restated. T064 needs a packet capture, T068
needs Scenario 5 completed in a browser, and T069 is the Week 3 checkpoint — a working day of real
failures, which no implementation pass can produce.

### What closed

T070–T077 are done and covered: 463 tests, up 20 from the Phase 8 total. `ProjectMemoryTests` holds
the FR-003 behaviour including the migration of a store written before the column existed, and
`RenderNoticeTests` now asserts that every surface showing captured text renders a redaction as a
chip — source and diffs were the two that did not.


---

## Phase 11: Developer experience (requested during Week 3)

Two enhancements asked for after the convergence passes, while testing `serve` against a
real exception. **Neither has a requirement in [spec.md](./spec.md)** — they are new scope,
recorded here so a later `/speckit-converge` reads them as intended rather than as
`unrequested` additions. They should be written up as FRs before Week 3 is called done.

- [X] T081 Offer the project root the trace points at: read the absolute paths of `not_in_project` frames, compute the shared directory and its ancestors, and open the folder chooser there. **Deliberately does not switch projects** — the path comes from pasted text, and `ProjectDetector` accepts any readable directory, so a one-click switch would let a paste choose what Backstory indexes and reads (Principle VIII). The developer confirms in the chooser and gets FR-002's detection line
- [X] T082 Re-analyse the paste automatically after switching projects, so the fix costs no retyping and no restart of the host
- [X] T083 [P] Link a resolved frame and suspect to the editor at that line, via `vscode://file/{path}:{line}`. Permitted by research R2's own reasoning: Backstory renders a link, the browser asks, the operating system launches. Backstory starts no process, and `EditorLinkTests.TheHostStillStartsNoProcess` keeps it that way
- [X] T084 [P] `tests/Backstory.Tests/EditorLinkTests.cs`: the scheme is a fixed literal so a path cannot become one; only resolved paths become links; the root offer never posts a project

### What was not built, and why

**The one-click "Set project root to X" button.** It was the request, and it is the one
thing here that would have crossed a non-negotiable principle: pasted text nominating a
directory that Backstory then indexes, reads onto the screen, and can carry into a brief.
`ProjectDetector.Detect` validates that a path exists and is readable — not that it looks
like anybody's code — so a directory of private keys is an acceptable project root as far
as the code is concerned.

The flow costs one extra click and keeps the boundary: the chooser opens at the suggested
path, the developer sees the folder and what was detected in it, and re-analysis then
happens on its own. Overturning this is a decision to take in the open — it would want an
amendment to Principle VIII rather than a change to `roots.js`.

**No endpoint changed.** Both features are rendering over the document and the endpoints
that already existed, which is why `contracts/ui-api.md` still describes the whole surface.
