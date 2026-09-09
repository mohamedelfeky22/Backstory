# Feature Specification: The Agent Loop

**Feature Branch**: `main` (no branch hook configured)

**Created**: 2026-09-09

**Status**: Draft

**Input**: User description: "Week 4 from Build Spec Section 13: agent subprocess execution, live output panel, solution view with diff rendering, case memory made visible, and the CLI wrapper. The demonstrable outcome is the full loop — paste, analyse, click Fix with <agent>, watch the agent work, read what it changed and why, mark it solved — ready to show publicly. Agent profiles are a command, arguments and a working directory, with detection and presets for common agent CLIs including local ones such as `ollama run`; there is no provider client and no network call. Backstory never writes the patch: the agent edits under its own approval flow and Backstory renders the result."

## Clarifications

### Session 2026-09-09

- Q: When the developer activates "Fix with <agent>", does sending the brief take a second confirming click? → A: One click. The estimate rides on the action itself and the exact brief is readable inline beforehand; the click is the explicit action and it sends.
- Q: When a command run through the wrapper fails, how does the developer get from their terminal to the case? → A: The wrapper prints the case identifier and the address to read it at, and starts nothing. Section 4.2's "opened in Backstory" is a printed line, not a launched process.
- Q: How much of a running agent's output should Backstory hold, and what happens beyond that? → A: 2 MB per run. The oldest output is dropped and a notice renders where it was; the case record keeps the same 2 MB.
- Q: How should the brief reach the agent by default? → A: On standard input. A profile may instead place the brief, or the path to it, among the arguments — so an argument-style agent is configurable, but nothing puts the brief on a command line unless the developer asked for it.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Hand the case to my agent and watch it work (Priority: P1)

A developer looking at an analysis reads the pinned action: it names their agent and states how large
the brief would be, with the exact text one disclosure away on the same screen. They activate it —
one action, no confirmation step — and a panel opens showing their own agent running in their own
project: the files it is reading, the commands it is proposing, the edits it is making, as they
happen. They never leave the application.

**Why this priority**: This is step 4 of the five — the one Backstory has spent three weeks
preparing for and the one it does not own. Build Spec Section 13 names the full loop as the Week 4
deliverable and AC-9 is its criterion. Without this story the product stops at Copy brief.

**Independent Test**: With an agent configured, analyse a real failure, activate the primary action,
and confirm the agent's output appears progressively rather than arriving at the end, and that what
was sent is what was shown.

**Acceptance Scenarios**:

1. **Given** an analysis on screen and a configured agent, **When** the developer looks at the
   primary action, **Then** it names the agent that will be run.
2. **Given** the same, **When** the developer reads the primary action, **Then** it states the
   estimated size of what would be sent against the budget, before anything has been sent.
3. **Given** the developer wants to know exactly what would be sent, **When** they open the preview
   beside the action, **Then** the full text is shown on the same screen, still unsent.
4. **Given** the developer activates the primary action, **When** it takes effect, **Then** the agent
   starts — no further confirmation stands between the action and the run.
5. **Given** the agent is running, **When** it produces output, **Then** that output appears
   progressively while it runs, not only when it finishes.
6. **Given** the agent emits a file read, a command, or an edit, **When** it appears in the panel,
   **Then** it is rendered as a compact labelled row rather than as raw text.
7. **Given** the agent emits colour codes and control characters, **When** they are rendered,
   **Then** the panel shows readable text with no escape sequences and no broken characters.
8. **Given** any rendered output, **When** the developer wants the unfiltered stream, **Then** a
   toggle shows exactly what the agent wrote.
9. **Given** a brief has been sent, **When** the developer looks at the privacy indicator, **Then**
   it states that content was shared with that agent and offers the record of what was sent.
10. **Given** the agent changes files in the project, **When** it does so, **Then** those changes are
    the agent's own, made under the agent's approval flow, and Backstory has written nothing.

---

### User Story 2 - Read what changed and why, not a transcript (Priority: P2)

The agent exits. The developer who was not watching gets a result: one line saying what was wrong
and what was done about it, the changed files as a rendered diff, and the agent's own explanation as
prose. From there they can open a file in their editor, ask a follow-up, mark the case solved, or
discard it.

**Why this priority**: Section 6.4 sets the design goal — a developer who did not watch can
understand both what was wrong and what changed in under a minute. A transcript is what they would
have had without this product. It ranks below US1 only because a live panel with no summary is still
a working loop, while a summary with no run is nothing.

**Independent Test**: Run an agent that edits a file and confirm that on exit the view shows the
changed file as a diff and an explanation — sourced from the working tree and from the agent's own
output respectively — with the four actions available.

**Acceptance Scenarios**:

1. **Given** an agent has finished, **When** the view appears, **Then** a single line at the top
   states what was wrong and what was done.
2. **Given** the agent changed files, **When** the developer reads the view, **Then** each changed
   file is shown as a rendered diff of the actual change on disk.
3. **Given** the agent produced a closing explanation, **When** the view appears, **Then** it is
   shown as prose rather than as terminal output.
4. **Given** the view is open, **When** the developer chooses to open a changed file, **Then** it
   opens at the changed line in their editor.
5. **Given** the view is open, **When** the developer adds a follow-up note, **Then** the agent runs
   again in the same working directory with that note included, and the new result replaces the old.
6. **Given** the view is open, **When** the developer marks the case solved, **Then** it is recorded
   as solved and shows as solved wherever cases are listed.
7. **Given** the agent exited having changed nothing, **When** the view appears, **Then** it says so
   plainly rather than showing an empty diff.
8. **Given** the agent exited with a failure, **When** the view appears, **Then** the failure is
   stated with its exit status and the output remains readable.

---

### User Story 3 - Stop it (Priority: P3)

An agent is doing the wrong thing, or taking too long, or the developer has seen enough. They press
Stop and it stops. Closing the application stops it too.

**Why this priority**: AC-10 is a release-gate criterion with a one-second bound, and it is the
condition on which the rest is acceptable at all: a subprocess with permission to edit code that
cannot be stopped is not a feature. It ranks below the result only because a run nobody wants to
stop is the common case.

**Independent Test**: Start a long-running agent, press Stop, and time the process's disappearance.
Then start another and close the application; confirm no descendant survives.

**Acceptance Scenarios**:

1. **Given** an agent is running, **When** the developer looks at the panel, **Then** a Stop control
   is visible without scrolling.
2. **Given** the developer presses Stop, **When** one second has passed, **Then** the agent process
   and everything it started are gone.
3. **Given** an agent is running, **When** the application is closed, **Then** no process it started
   survives.
4. **Given** a run was stopped, **When** the developer reads the view, **Then** it says the run was
   stopped rather than presenting partial work as a result.
5. **Given** a run was stopped, **When** the developer looks at the project, **Then** any edits the
   agent had already made are still there, and the view says the work is incomplete.

---

### User Story 4 - Tell it which agent I use, or use none (Priority: P4)

On first run the developer is asked which agent they use, from a list of the ones actually found on
their machine, with a manual option and the freedom to skip. A developer who skips, or who has no
agent at all, still has the whole product: the primary action copies the brief.

**Why this priority**: AC-11 makes "fully usable with no agent configured" a release criterion and
Section 3.1 puts the question in the first-run flow. It ranks here because a developer with an agent
configures it once, and a developer without one must never be blocked by the question.

**Independent Test**: Start with no agent configured and confirm the primary action copies a valid
brief; configure one by choosing a detected entry and confirm the action changes; configure one by
hand with a command that does not exist and confirm the failure is stated and the product still
works.

**Acceptance Scenarios**:

1. **Given** a first run, **When** the developer is asked about an agent, **Then** the list offered
   is of agents found on this machine, with a manual option, and the question can be skipped.
2. **Given** no agent is configured, **When** the developer looks at the primary action, **Then** it
   copies the brief, and no disabled control stands in its place.
3. **Given** an agent is configured by hand, **When** the developer supplies a command, arguments and
   a working directory, **Then** it is used exactly as given.
4. **Given** a configured agent whose command cannot be started, **When** the developer activates it,
   **Then** the reason is stated on the same screen and the action falls back to copying the brief.
5. **Given** an agent is configured, **When** the developer returns later, **Then** it is still
   configured, and it belongs to the project rather than to the machine.
6. **Given** a configured agent, **When** the developer changes or removes it, **Then** they can do
   so without editing a file by hand.

---

### User Story 5 - This happened before, and here is what fixed it (Priority: P5)

A developer pastes an error this project has seen before. Before any agent runs, the analysis says
so: when it happened, and what the agent changed last time. If they run the agent anyway, the agent
is told as well.

**Why this priority**: AC-12 is a release criterion, and Section 9 calls case memory the one piece of
persistence worth building in V1 because it costs almost nothing and compounds. It ranks below the
loop because it is worthless until there are runs to remember, which is what the stories above
create.

**Independent Test**: Solve a case, then paste the same error again with its variable parts
differing, and confirm the prior resolution is shown before the agent is offered and appears in the
brief.

**Acceptance Scenarios**:

1. **Given** a case whose error was solved before in this project, **When** the analysis appears,
   **Then** it states that this happened before, when, and what was changed.
2. **Given** the prior resolution is shown, **When** the developer sends the brief, **Then** the
   brief carries it, so the agent does not rediscover it.
3. **Given** an error seen before in a different project, **When** the analysis appears, **Then**
   nothing is recalled from that project.
4. **Given** a prior case that was never solved, **When** the analysis appears, **Then** it is not
   presented as a resolution.
5. **Given** the same error differing only in numbers, identifiers, paths and timestamps, **When** it
   is matched, **Then** it is recognised as the same error.

---

### User Story 6 - Catch the failure where it happened (Priority: P6)

A developer runs their build or test command through Backstory. When it succeeds, nothing happens and
the output is exactly what it would have been. When it fails, the output is captured and a case is
waiting for them, already analysed.

**Why this priority**: Section 4.2 makes this the second and last input mode, and it removes the
copy-and-paste step from the common case. It is last because paste is primary and the product is
complete without it — but Section 13 names it as Week 4 work, so it ships this week.

**Independent Test**: Run a passing command through the wrapper and confirm the output and exit code
are unchanged and nothing was captured. Run a failing one and confirm a case exists, analysed, with
the captured output as its input.

**Acceptance Scenarios**:

1. **Given** a command that succeeds, **When** it is run through the wrapper, **Then** its output and
   its exit code reach the developer unchanged and no case is created.
2. **Given** a command that fails, **When** it is run through the wrapper, **Then** its output is
   captured, a case is created, and the developer is told how to reach it.
3. **Given** a captured failure, **When** the wrapper finishes, **Then** it prints that case's
   identifier and where to read it, and leaves nothing running to present it.
4. **Given** a command run through the wrapper, **When** it produces output, **Then** the developer
   sees that output as it happens, not only when the command ends.
5. **Given** the wrapper has finished, **When** the developer checks what is running, **Then**
   nothing from the wrapper remains.
6. **Given** an interactive command, **When** it is run through the wrapper, **Then** the developer
   can still interact with it.

---

### Edge Cases

- **An agent that never exits.** A run must remain stoppable, and a run that has produced nothing for
  a long time must still be one the developer can end and understand.
- **An agent that produces enormous output.** A model looping over a file, or a tool dumping a
  binary, must not exhaust memory or make the panel unusable. The 2 MB bound applies, the oldest
  output goes first, and the panel says where it was.
- **An agent that changes nothing.** A refusal, a question, or a plain answer with no edit is a
  legitimate outcome and must be rendered as one.
- **An agent that edits a file outside the project.** The agent's own approval flow governs whether
  it may; what Backstory *shows* must not quietly pretend it did not happen.
- **An agent whose output is not text.** Binary, invalid encoding, or a control sequence that
  repositions the cursor. None of it may reach the screen as markup or as mojibake.
- **An agent whose final output contains directives addressed at Backstory or at a later agent.**
  Agent output is captured text like any other: data, never instruction.
- **An agent that asks a question and waits.** The developer must be able to tell it is waiting
  rather than working, and to stop it.
- **A second Fix while one is running.** One run at a time per case; the developer must be told which
  is true rather than getting two agents in one working tree.
- **The project changed under the run.** Files the developer edited while the agent worked must not
  be attributed to the agent.
- **A configured agent that was uninstalled.** Stated on the same screen, with the brief still
  copyable.
- **A configured command that is not an agent at all.** Nothing may be inferred about a command
  beyond what the developer configured: it is run, and its output is rendered.
- **A brief that exceeds the budget.** The developer sees the estimate and what was omitted before
  sending, not after.
- **A brief too long for the command line it was configured onto.** A profile that puts the brief in
  its arguments has a limit the standard-input form does not. The send is refused with the reason,
  never silently cut down to a brief that no longer says what it claims to.
- **A wrapped command that is killed, or writes only to standard error, or produces megabytes of
  output.** All ordinary, all bounded, and none may change the exit code the developer sees.
- **Marking a case solved twice**, or marking one that was already solved elsewhere.

## Requirements *(mandatory)*

Requirement identifiers are per-feature. FR-0xx below belong to this feature and are distinct from
the identically numbered requirements in features 001, 002 and 003.

### Functional Requirements

**Choosing an agent**

- **FR-001**: System MUST let a developer nominate an agent as a command, its arguments, a working
  directory and how the brief reaches it, without editing a file by hand.
- **FR-002**: System MUST offer, on first run, a list of agent commands actually present on this
  machine together with a manual option, and MUST allow the question to be skipped.
- **FR-003**: System MUST remember the configured agent against the project it was configured for.
- **FR-004**: System MUST allow the configured agent to be changed or removed from within the
  interface.
- **FR-005**: System MUST run the configured command exactly as configured, and MUST NOT add,
  reorder, or infer arguments the developer did not supply.
- **FR-006**: System MUST state, on the same screen and without a modal, why a configured agent could
  not be started, and MUST leave the product usable.

**Sending the brief**

- **FR-007**: System MUST send only as the result of an explicit action by the developer, and MUST
  NOT send as a consequence of analysing a case, opening one, or returning to one.
- **FR-008**: System MUST state the estimated size against the configured budget on that action
  itself, and MUST make the exact text that would be sent readable on the same screen before the
  action is taken, without a further step to reach it.
- **FR-009**: System MUST state what was omitted from the brief to fit the budget, before it is sent.
- **FR-010**: System MUST send the brief and nothing else — no additional file, no directory listing,
  no separate transmission of captured text.
- **FR-010a**: System MUST deliver the brief on the agent's standard input by default, and MUST place
  the brief, or the path to the written brief, among the arguments only where the developer's profile
  says to. It MUST refuse to send, with a reason naming the budget, rather than truncate a brief that
  will not fit on a command line.
- **FR-011**: System MUST keep the exact content sent retrievable for the life of the case.
- **FR-012**: System MUST change the visible privacy state, once a brief has been sent, to name the
  agent it was shared with.
- **FR-013**: System MUST make the brief copyable whether or not an agent is configured.

**Running the agent**

- **FR-014**: System MUST run the agent as a child process in the configured working directory.
- **FR-015**: System MUST show the agent's output progressively while it runs.
- **FR-016**: System MUST render agent output readably — recognisable activity as compact labelled
  rows, terminal control sequences removed — and MUST offer a toggle to the unmodified stream.
- **FR-017**: System MUST retain at most 2 MB of output per run, discarding the oldest first, and
  MUST render a notice where the discarded output would have been. The case record keeps the same
  2 MB and no more.
- **FR-018**: System MUST present a Stop control while a run is in progress.
- **FR-019**: System MUST end a stopped run, and every process it started, within 1 second.
- **FR-020**: System MUST leave no process running when the application is closed.
- **FR-021**: System MUST allow only one run at a time for a case, and MUST say so rather than
  starting a second.
- **FR-022**: System MUST distinguish, in what it shows, a run that finished from one that failed to
  start, failed while running, or was stopped.
- **FR-023**: System MUST NOT write to the developer's source files, compose a patch, or apply one.
  Every change to the project is the agent's own.

**The solution**

- **FR-024**: System MUST present, when a run ends, a single line stating what was wrong and what was
  done.
- **FR-025**: System MUST show the changes made to the project during the run as a rendered diff of
  what is actually on disk.
- **FR-026**: System MUST show the agent's own explanation as prose, distinct from its streamed
  output.
- **FR-027**: System MUST state plainly when a run changed nothing.
- **FR-028**: System MUST offer, from the solution: opening a changed file in the developer's editor,
  a follow-up, marking the case solved, and discarding the result.
- **FR-029**: System MUST run the agent again, in the same working directory and with the developer's
  follow-up note included, when a follow-up is given.
- **FR-030**: System MUST record every run against its case — what was sent, when it started and
  ended, how it ended, and what it produced.
- **FR-031**: System MUST render all agent output, explanations and diffs as text, never as markup
  and never as instruction.

**Case memory**

- **FR-032**: System MUST recognise an error already seen in this project, matching on the error with
  its variable parts disregarded.
- **FR-033**: System MUST show a prior occurrence before an agent is offered, stating when it
  happened and what was changed if it was solved.
- **FR-034**: System MUST include a prior resolution in the brief.
- **FR-035**: System MUST NOT recall a case from a different project.
- **FR-036**: System MUST let a developer mark a case solved, and MUST show that state wherever cases
  are listed.
- **FR-037**: System MUST NOT present an unsolved prior case as a resolution.

**The CLI wrapper**

- **FR-038**: System MUST run a single command supplied by the developer and pass its output and exit
  code through unchanged.
- **FR-039**: System MUST capture nothing and create nothing when that command succeeds.
- **FR-040**: System MUST capture the command's output when it fails, create a case for it, and print
  that case's identifier together with the address it can be read at. It MUST NOT start the interface,
  a browser, or any other process to present it.
- **FR-041**: System MUST show the wrapped command's output as it happens.
- **FR-042**: System MUST keep the wrapped command interactive — input reaching it, and its behaviour
  unchanged by being wrapped.
- **FR-043**: System MUST exit when the wrapped command exits, leaving nothing running.
- **FR-044**: System MUST run only the command the developer typed — never a command it chose, never
  a retry, never a second command.

**Boundaries that still hold**

- **FR-045**: System MUST NOT make a network request, and MUST NOT contact a model, service or
  provider. The only thing that reaches an agent is the brief, handed to a process on this machine.
- **FR-046**: System MUST redact secrets before display and before any brief is generated, with no
  means of switching redaction off.
- **FR-047**: System MUST wrap captured content in the untrusted-content boundary in every brief,
  including a brief carrying a prior resolution or a follow-up note.
- **FR-048**: System MUST treat the developer's follow-up note as content, and MUST NOT let it alter
  the standing instructions of the brief.
- **FR-049**: System MUST NOT run when the developer is not using it — no part of this feature
  survives the application closing.
- **FR-050**: System MUST NOT use a modal dialog anywhere in the main flow, including the pre-send
  preview of FR-008.

### Key Entities

- **Agent profile**: What the developer nominated — a label, a command, its arguments, a working
  directory, and where the brief goes (standard input by default). Belongs to a project. Carries no
  credential, no endpoint, and no model name that Backstory interprets.
- **Run**: One invocation of the agent for one case: the brief that was sent, its estimated size, the
  redaction count, when it started and ended, how it ended, what it produced, and the change it left
  behind. The record of what was shared and what came back.
- **Solution**: What a finished run is shown as — the one-line summary, the diff of what changed, and
  the agent's explanation. Derived from the run and the project, not a second store of the truth.
- **Follow-up**: A developer's note that causes another run. Content in the next brief, never an
  instruction to Backstory.
- **Wrapped invocation**: One command the developer ran through Backstory, alive only for that
  command, leaving a case behind if it failed.
- **Prior occurrence**: A case in this project whose error matches this one, with what was changed if
  it was solved.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Activating the primary action with an agent configured launches that agent, streams its
  output while it works, and ends in a rendered diff and an explanation.
- **SC-002**: The text sent to the agent is shown in full, with its size estimate, before it is sent,
  and matches the content later retrievable from the run record byte for byte.
- **SC-003**: Stopping a run ends the agent process and every process it started within 1 second,
  measured.
- **SC-004**: Closing the application while a run is in progress leaves no surviving process.
- **SC-005**: With no agent configured, the primary action copies a valid brief and every other part
  of the product behaves identically.
- **SC-006**: A developer who did not watch the run can state what was wrong and what changed, from
  the solution view alone, in under a minute.
- **SC-007**: Every file changed during a run appears in the rendered diff, and no file that did not
  change appears.
- **SC-008**: Re-pasting a previously solved error surfaces the prior resolution before the agent is
  invoked, and that resolution appears in the brief.
- **SC-009**: The same error differing only in numbers, identifiers, paths and timestamps is
  recognised as the same error; an error from another project is not.
- **SC-010**: A brief for a case with at least five resolved frames stays within the configured token
  budget.
- **SC-011**: A command run through the wrapper that succeeds produces byte-identical output and the
  same exit code as running it directly, and leaves no case.
- **SC-012**: A command run through the wrapper that fails leaves exactly one case whose captured
  input is that command's output.
- **SC-013**: A full session, including a complete agent run, makes no network request, verifiable by
  packet capture.
- **SC-014**: No file in the developer's project is modified by Backstory itself during any run.
- **SC-015**: Agent output containing markup, control sequences, or text addressed to an agent is
  displayed as characters, and is carried into any subsequent brief inside the untrusted-content
  boundary.
- **SC-016**: Idle memory stays below 200 MB with a run in progress, including a run that has
  produced more output than the 2 MB retention bound, and cold start to interactive remains under
  2 seconds.
- **SC-017**: The interface presents no modal dialog at any point in the loop, including the
  pre-send preview.

### The Week 4 gate

Week 3's gate was a judgement about usefulness. Week 4's is the release gate itself:

> **AC-1 through AC-15 of Build Spec Section 12, all passing, on a real failure in a real
> repository.**

Eleven are already met by features 001 to 003. Week 4 is the week the remaining four — AC-9, AC-10,
AC-11 and AC-12 — become true, and the week the other eleven must be shown not to have regressed
while it happened. Section 13 asks for the full loop "ready to show publicly", and the honest test of
that is a stranger watching it once.

## Assumptions

- **There is no provider, no client, and no model inside Backstory (load-bearing).** "Support for a
  local model" means an agent profile whose command happens to run locally: `ollama run <model>` is
  configured exactly as `claude` is, as a command with arguments. Backstory speaks no provider's
  protocol, does not know what a model is, and cannot open a connection to one — including to a
  service on this machine. Principle III bans the request and Principle I bans the inference, and
  neither admits the loopback exception the interface host was granted, because asking a local server
  for a completion is Backstory asking a model a question. A provider integration would be a
  constitutional amendment, not an implementation detail.
- **Backstory never produces a patch (load-bearing).** The diff in the solution is read back from the
  project after the agent has worked: the agent's changes, observed — not Backstory's changes,
  authored. That is the difference between "automated patch generation", which Principle II gives to
  the agent exclusively, and rendering a result, which is step 5. It also makes the diff true by
  construction, because it is what is on disk rather than what the agent said it did.
- **The explanation is the agent's, extracted rather than composed.** Backstory selects the closing
  portion of the agent's own output and presents it as prose. It does not summarise, paraphrase or
  score it, because doing so would need the intelligence Principle I forbids. When there is nothing
  to extract, the view says so rather than inventing a summary.
- **A follow-up is a new run, not a resumed conversation.** Backstory holds no conversation state and
  does not reconnect to a finished process. The note travels in the next brief, in the same working
  directory. An agent that keeps its own session across invocations does so on its own terms.
- **The wrapper runs the developer's command, and that is a third confined exception
  (load-bearing).** Principle VI permits read-only Git queries and the agent subprocess. `bst <cmd>`
  is neither, and Build Spec Section 4.2 requires it. The reading taken here is that the prohibition
  is on Backstory executing project commands *of its own accord*: the wrapper runs exactly the
  argument vector the developer typed, once, never through a shell, never chosen, inferred or
  retried. If that reading is wrong, the wrapper is the thing to cut — and Section 4.2 with it.
- **One run at a time, per case.** Two agents editing one working tree is a class of bug this product
  exists to avoid creating.
- **Discard closes the result and nothing else (settled).** It returns the developer to the analysis,
  leaves the run in the record because FR-011 needs what was sent to stay retrievable, and leaves the
  case where it is — the error has not gone away. It never undoes the agent's edits, which Backstory
  could not do without writing to source.
  Raised in clarification, left open, and settled here on the narrowest meaning: the word does what
  it does everywhere else in the product, and nothing disappears from the recent list because
  somebody closed a panel. The alternative — that Discard also marks the case `discarded`, a status
  the store carries from Build Spec Section 10 — conflates two different judgements: *this attempt
  did not work* and *I am done with this error*. The second already has its own action, and it is
  Mark solved's opposite rather than its neighbour. If a developer turns out to want it, it is one
  status write and one endpoint away.
- **The store already has room for this.** The `runs` table and the project's agent profile were
  written into the schema in Week 2 against this week's need, so case memory becoming visible is
  mostly a matter of showing what is already recorded.
- **Preset agent commands are a default, not a decision (see checklist notes).** Build Spec Section 15
  left "which agent CLIs ship with built-in presets" open, and the constitution's claim to have
  resolved every Section 15 question does not cover it. The assumption taken is detection by looking
  for known commands on this machine, with a manual option that makes the preset list a convenience
  rather than a constraint — so being wrong about the list costs a developer one configuration step,
  not the feature.
- **Screen 3 is a screen, not a mode.** The solution replaces the analysis view and returns to it,
  keeping the three-screen shape of Section 7.1 rather than growing a fourth.
- **Budgets are inherited.** The 2-second analysis, 2-second cold start and 200 MB idle budgets are
  unchanged. A running agent is the developer's own process and its cost is theirs, but Backstory's
  share of memory must not grow to hold its output.
