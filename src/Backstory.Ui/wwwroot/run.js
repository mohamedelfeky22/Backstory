// The agent working, live.
//
// Polling rather than a push transport, and that is a decision rather than a shortcut:
// the request guard requires the session token in a header, and EventSource cannot send
// one. Adopting server-sent events would mean exempting exactly one endpoint from the
// token check — the endpoint that streams a subprocess's output, which is the last one
// that should be the exception.
//
// The poll doubles as the heartbeat, so a developer watching a run keeps the host alive
// by watching it, and one who closes the tab stops both at once. That is Principle IV,
// not an oversight: a run that outlived the window would be something editing source
// while nobody was looking.

import { el, box, fill } from "./render/text.js";
import { renderActivity } from "./render/activity.js";
import { api, show, state } from "./app.js";

const INTERVAL = 250;

/** What is on screen for the run being watched. */
const view = {
  runId: null,
  text: "",
  from: 0,
  dropped: 0,
  raw: false,
  timer: null,
  ended: false,

  // True while the "what was sent" record is on screen. The poll keeps running, because
  // it is the heartbeat too; it just stops painting.
  recordOpen: false,

  // When output last changed. An agent that has stopped producing anything may be
  // thinking, or may be waiting for an answer it will never get — and the developer has
  // to be able to tell, because the difference decides whether they press Stop.
  lastChangeAt: 0,
};

/** Past this, a silent run is worth remarking on rather than assuming. */
const QUIET_MILLISECONDS = 10_000;

export function isRunning() {
  return view.runId !== null && !view.ended;
}

/**
 * Hands a case back to the agent with a note, from the solution view.
 *
 * A new run, not a resumed conversation: Backstory holds no conversation state and does
 * not reconnect to a finished process. The previous run's record is untouched, so what was
 * sent and what came back stays exactly as it was.
 */
export async function watchRun(previousRunId, agentLabel, note) {
  stopWatching();
  reset();

  show(box("div", "working", el("p", null, "Handing it back to " + agentLabel + "…")));

  try {
    const started = await api("/api/run/" + previousRunId + "/follow-up", {
      method: "POST",
      body: JSON.stringify({ note }),
    });

    view.runId = started.run_id;
    state.lastRunId = started.run_id;
    markShared(agentLabel);

    render(agentLabel, "running");
    view.timer = setInterval(() => poll(agentLabel), INTERVAL);
  } catch (error) {
    show(box("div", "failure", el("p", null, error.message)));
  }
}

function reset() {
  view.recordOpen = false;
  view.lastChangeAt = Date.now();
  view.runId = null;
  view.text = "";
  view.from = 0;
  view.dropped = 0;
  view.ended = false;
}

/**
 * Starts a run and watches it.
 *
 * @param caseId the case being handed over
 * @param agentLabel what to call the agent on screen
 * @param note a follow-up, when the developer is handing it back
 */
export async function startRun(caseId, agentLabel, note = null) {
  stopWatching();
  reset();

  show(box("div", "working", el("p", null, "Starting " + agentLabel + "…")));

  try {
    const started = await api("/api/run", {
      method: "POST",
      body: JSON.stringify(note === null ? { case_id: caseId } : { case_id: caseId, note }),
    });

    view.runId = started.run_id;
    state.lastRunId = started.run_id;

    // Principle VII: once a brief has left the machine the indicator says so, and says
    // to whom.
    markShared(agentLabel);

    render(agentLabel, "running");
    view.timer = setInterval(() => poll(agentLabel), INTERVAL);
  } catch (error) {
    // FR-006: say why, on this screen, and leave the product working. The commonest real
    // case is an agent that was uninstalled since it was configured — which costs the
    // developer the run, not the analysis, and never the brief.
    const page = box("div", "failure", el("p", null, error.message));
    const note = el("p", "muted", "");

    const copy = el("button", "primary", "Copy the brief instead");
    copy.type = "button";
    copy.addEventListener("click", async () => {
      // Not the pinned button: that one sends when an agent is configured, and this is
      // the path where sending is what just failed.
      const { copyBriefToClipboard } = await import("./app.js");
      await copyBriefToClipboard(note);
    });

    const change = el("button", "ghost", "Choose a different agent");
    change.type = "button";
    change.addEventListener("click", async () => {
      const { askAboutAgent } = await import("./app.js");
      await askAboutAgent();
    });

    page.appendChild(box("div", "solution-row", copy, change));
    page.appendChild(note);
    show(page);
  }
}

async function poll(agentLabel) {
  if (view.runId === null) return;

  try {
    const update = await api("/api/run/" + view.runId + "?from=" + view.from);

    if (update.output.length > 0) view.lastChangeAt = Date.now();

    view.text += update.output;
    view.from = update.next;
    view.dropped += update.dropped_bytes;

    if (update.state === "ended") {
      view.ended = true;
      stopWatching();

      if (view.recordOpen) return;

      // The run is over, so what the developer wants is the result rather than the
      // transcript. Section 6.4: a result, not a transcript — the output stays one
      // click away inside it.
      const { showSolution } = await import("./solution.js");
      await showSolution(view.runId, view.text);
      return;
    }

    if (!view.recordOpen) render(agentLabel, "running");
  } catch (error) {
    stopWatching();
    view.ended = true;
    show(box("div", "failure", el("p", null, error.message)));
  }
}

function stopWatching() {
  if (view.timer !== null) {
    clearInterval(view.timer);
    view.timer = null;
  }
}

/**
 * Stop, and everything the agent started stops with it (AC-10).
 *
 * The button says so on the click rather than on the next poll. A quarter of a second
 * of a control that looks like it did nothing is how a developer ends up pressing it
 * three times — and this is the control they reach for when something is going wrong.
 */
async function stop(button) {
  if (view.runId === null) return;

  if (button) {
    button.textContent = "Stopping…";
    button.disabled = true;
  }

  try {
    // The host answers after the process tree is gone, not after the signal is sent, so
    // this await is the one-second bound of AC-10 rather than a claim about it.
    await api("/api/run/" + view.runId + "/stop", { method: "POST" });
  } catch {
    // The run may have ended between the click and the request. The next poll settles
    // which, and either way the process is gone.
  }
}

const ENDING = {
  completed: "Finished.",
  failed: "The agent exited with an error.",
  stopped: "Stopped.",
  failed_to_start: "That agent could not be started.",
};

/**
 * What a stopped run leaves behind, said plainly.
 *
 * Backstory cannot undo the agent's edits — that would mean writing to the developer's
 * source, which Principle VI forbids and which is the whole shape of this product. So
 * the honest thing is to say the work is incomplete and the changes are real, rather
 * than presenting partial work as a result or implying the project is back as it was.
 */
function incompleteNotice() {
  return el(
    "p",
    "notice",
    "The work is incomplete. Anything the agent had already changed is still on disk — "
      + "Backstory does not undo an agent's edits, because it never writes to your source.",
  );
}

function render(agentLabel, status, exitCode) {
  const page = box("div", "run");

  const heading = box("div", "run-head",
    el("h1", null, status === "running" ? agentLabel + " is working" : agentLabel));

  if (status === "running") {
    const stopButton = el("button", "stop", "Stop");
    stopButton.type = "button";
    stopButton.addEventListener("click", () => stop(stopButton));
    heading.appendChild(stopButton);
  }

  page.appendChild(heading);

  if (status !== "running") {
    const line = ENDING[status] || "The run ended.";

    page.appendChild(el(
      "p",
      status === "completed" ? "run-ended" : "run-ended run-ended-bad",
      exitCode === null || exitCode === undefined ? line : line + " (exit " + exitCode + ")",
    ));

    if (status === "stopped") {
      page.appendChild(incompleteNotice());
    }
  }

  const toggle = el("button", "raw-toggle", view.raw ? "Show as rows" : "Show raw output");
  toggle.type = "button";
  toggle.addEventListener("click", () => {
    view.raw = !view.raw;
    render(agentLabel, status, exitCode);
  });

  page.appendChild(toggle);

  // An agent that has gone quiet may be thinking, or may be waiting for an answer it will
  // never get: Backstory holds its standard input open and nobody is typing into it. It
  // cannot tell which, so it says what it can see — how long there has been nothing — and
  // leaves the judgement to the developer, whose Stop button is right there.
  if (status === "running" && view.text.length > 0) {
    const quiet = Date.now() - view.lastChangeAt;

    if (quiet > QUIET_MILLISECONDS) {
      page.appendChild(el("p", "notice",
        "No output for " + Math.round(quiet / 1000) + " seconds. It may be working, or it "
          + "may be waiting for an answer — Backstory cannot tell, and cannot type one."));
    }
  }

  page.appendChild(view.text.length === 0
    ? el("p", "muted", status === "running" ? "Waiting for the agent…" : "The agent wrote nothing.")
    : renderActivity(view.text, { raw: view.raw, dropped: view.dropped }));

  show(page);
}

/**
 * The privacy state, once a brief has left.
 *
 * Section 7.5 wants this visible at all times, and it is the one thing on screen that
 * must never overstate what stayed local.
 */
function markShared(agentLabel) {
  const privacy = document.getElementById("privacy");
  if (!privacy) return;

  privacy.textContent = "Shared with " + agentLabel;
  privacy.className = "privacy privacy-shared privacy-clickable";
  privacy.title = "Click to read exactly what was sent.";

  // Principle VII does not stop at telling the developer that something was shared: it
  // requires "a click-through record of exactly what was sent". Recording the bytes and
  // giving nobody a way to read them satisfies the principle in the database and not in
  // the product, which is where it was until now.
  privacy.onclick = () => showWhatWasSent(state.lastRunId, agentLabel);
}

/** The record: the exact bytes, read back from the store rather than from memory. */
export async function showWhatWasSent(runId, agentLabel) {
  if (runId === null || runId === undefined) return;

  try {
    const sent = await api("/api/run/" + runId + "/sent");

    // The poll loop keeps running underneath — it is the heartbeat as well as the update —
    // but it must not paint over the record while the developer is reading it.
    view.recordOpen = true;

    const page = box("div", "sent-record");

    const back = el("button", "ghost", "← Back");
    back.type = "button";
    back.addEventListener("click", async () => {
      view.recordOpen = false;

      if (view.ended) {
        const { showSolution } = await import("./solution.js");
        await showSolution(view.runId, view.text);
      } else {
        render(agentLabel, "running");
      }
    });

    page.appendChild(back);

    page.appendChild(el("h1", null, "What was sent to " + (sent.agent_label || agentLabel)));

    page.appendChild(el("p", "muted",
      "Sent " + sent.sent_at + " · about " + sent.estimated_tokens + " tokens"
        + (sent.redaction_count > 0
            ? " · " + sent.redaction_count + " value(s) were masked before it left"
            : " · nothing needed masking")
        + ". It went to a program on this machine. Nothing left it."));

    // The exact bytes, as characters. This is the document the agent received, read back
    // from the run record rather than recomposed — a recomposition could differ from what
    // was actually sent, which is the one thing this screen must not do.
    page.appendChild(el("pre", "sent-brief", sent.markdown));

    show(page);
  } catch (error) {
    show(box("div", "failure", el("p", null, error.message)));
  }
}
