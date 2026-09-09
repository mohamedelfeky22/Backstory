// Screen state, the fetch wrapper, the keyboard, and the heartbeat.
//
// Two screens and no router. Section 7.1 lists three, the third is Week 4, and a
// routing layer for two states would be machinery in place of an if.

import { el, box, fill } from "./render/text.js";
import { renderAnalysis } from "./render/analysis.js";
import { renderInput } from "./input.js";
import { renderChooser } from "./chooser.js";

const SESSION = document.querySelector('meta[name="backstory-session"]').content;

const screen = document.getElementById("screen");
const projectButton = document.getElementById("project-button");
const pinned = document.getElementById("pinned");
const pinnedNote = document.getElementById("pinned-note");
const copyBrief = document.getElementById("copy-brief");
const agentButton = document.getElementById("agent-button");
const copyAlso = document.getElementById("copy-also");
const previewToggle = document.getElementById("preview-toggle");
const preview = document.getElementById("preview");

export const state = {
  project: null,
  detectedAgents: [],
  lastAnalysis: null,
  lastText: null,

  // Set only when the analysis on screen came from a stored case. The brief is then
  // composed from the case's own input rather than from the text we were handed back,
  // which has already been through the redactor — see the pinned action below.
  lastCaseId: null,

  pending: null,

  // The configured agent, or null. Null is a supported way to work, not a degraded one:
  // AC-11 makes "fully usable with no agent" a release criterion, so the pinned action
  // becomes Copy brief and nothing else changes.
  agent: null,

  // The brief for what is on screen, fetched once so the estimate can ride on the
  // action itself (FR-008) and the preview can show the exact text without a second
  // composition.
  brief: null,

  lastRunId: null,
};

/**
 * Every call to the host.
 *
 * The session token goes on every request. Without it the host refuses — which is what
 * stops a page open in another tab driving a program that reads the developer's source.
 */
export async function api(path, options = {}) {
  const response = await fetch(path, {
    ...options,
    headers: {
      ...(options.headers || {}),
      "X-Backstory-Session": SESSION,
      ...(options.body ? { "Content-Type": "application/json" } : {}),
    },
  });

  const text = await response.text();
  const body = text ? JSON.parse(text) : null;

  if (!response.ok) {
    throw new Error(body && body.error ? body.error : "that did not work.");
  }

  return body;
}

export function show(node) {
  fill(screen, node);
  window.scrollTo(0, 0);
}

export function showInput() {
  pinned.hidden = true;
  state.lastAnalysis = null;
  state.lastCaseId = null;
  renderInput();
}

/** Runs an analysis, superseding one already in flight (FR-010). */
export async function analyse(text) {
  const token = {};
  state.pending = token;
  state.lastText = text;
  state.lastCaseId = null;

  show(box("div", "working", el("p", null, "Reading your code…")));

  try {
    const result = await api("/api/analyze", {
      method: "POST",
      body: JSON.stringify({ text }),
    });

    // A newer paste started while this one was running. The developer wants the
    // second answer, so this one is dropped rather than flashed on screen first.
    if (state.pending !== token) return;

    state.lastAnalysis = result;
    state.brief = null;
    show(renderAnalysis(result, renderChooser));

    pinned.hidden = false;
    refreshPinned();
  } catch (error) {
    if (state.pending !== token) return;
    show(box("div", "failure", el("p", null, error.message)));
  }
}

export async function openCase(id) {
  show(box("div", "working", el("p", null, "Reading your code…")));

  try {
    const result = await api("/api/cases/" + id);
    state.lastAnalysis = result;
    state.lastText = result.raw_input;
    state.lastCaseId = id;
    state.brief = null;
    show(renderAnalysis(result, renderChooser));
    pinned.hidden = false;
    refreshPinned();
  } catch (error) {
    show(box("div", "failure", el("p", null, error.message)));
  }
}

/**
 * The brief for what is on screen, fetched once.
 *
 * A reopened case sends its id, not its text. What came back from the host is the
 * redacted raw input — composing a brief from that would hand the agent text with
 * "[redacted: api_key]" baked in where the case's own stored input would have been
 * redacted once, cleanly, by the pipeline. The endpoint accepts case_id for that reason.
 */
async function composeBrief() {
  if (state.brief) return state.brief;

  state.brief = await api("/api/brief", {
    method: "POST",
    body: JSON.stringify(state.lastCaseId === null
      ? { text: state.lastText }
      : { case_id: state.lastCaseId }),
  });

  return state.brief;
}

/**
 * The pinned action: what it says, and what it costs.
 *
 * FR-008 wants the estimate on the action before it is taken, so the brief is composed
 * as soon as an analysis is on screen and the label carries its size. With no agent
 * configured the action copies instead of sending — Section 6.5, and AC-11 — which is a
 * live action rather than a disabled one, because a developer can hand the brief to any
 * assistant themselves.
 */
async function refreshPinned() {
  const label = state.agent ? "Fix with " + state.agent.label : "Copy brief";
  showAgentInHeader();

  // Copy brief is the primary action with no agent, and a second control beside it when
  // there is one — never absent (FR-013).
  copyAlso.hidden = !state.agent;
  copyBrief.textContent = label;
  pinnedNote.textContent = "";
  preview.hidden = true;
  previewToggle.textContent = "Show what would be sent";

  try {
    const brief = await composeBrief();

    copyBrief.textContent = label + " · ~" + brief.estimated_tokens + " tokens";

    if (!brief.within_budget) {
      pinnedNote.textContent = "Over the " + brief.budget + " token budget.";
    } else if (brief.omitted && brief.omitted.length > 0) {
      // What was left out, said before it is sent rather than after (FR-009).
      pinnedNote.textContent = "Omitted to fit: " + brief.omitted.join("; ") + ".";
    }
  } catch {
    // The action still works; it just cannot promise a size yet.
  }
}

/** The exact text that would be sent, on the same screen, with nothing sent (FR-008). */
previewToggle.addEventListener("click", async () => {
  if (!preview.hidden) {
    preview.hidden = true;
    previewToggle.textContent = "Show what would be sent";
    return;
  }

  try {
    const brief = await composeBrief();

    // Captured text, in the one form that cannot become markup.
    preview.textContent = brief.markdown;
    preview.hidden = false;
    previewToggle.textContent = "Hide";
  } catch (error) {
    pinnedNote.textContent = error.message;
  }
});

/**
 * Copy brief, on its own terms.
 *
 * Exported because it is the fallback from anywhere — Section 6.5 makes it the primary
 * action with no agent, and FR-006 makes it the way out when a configured agent cannot be
 * started. It must not go through the pinned button, which sends when an agent is
 * configured: a developer whose agent just failed to start would be handed the same
 * failure again.
 */
export async function copyBriefToClipboard(note = pinnedNote) {
  if (note) note.textContent = "Composing…";

  try {
    const brief = await composeBrief();
    await navigator.clipboard.writeText(brief.markdown);

    if (note) {
      note.textContent = brief.within_budget
        ? "Copied — about " + brief.estimated_tokens + " tokens."
        : "Copied — about " + brief.estimated_tokens + " tokens, over the " + brief.budget + " budget.";
    }

    return true;
  } catch (error) {
    if (note) note.textContent = error.message;
    return false;
  }
}

copyAlso.addEventListener("click", () => copyBriefToClipboard());

copyBrief.addEventListener("click", async () => {
  // One click sends. The estimate is already on the button and the exact text is one
  // disclosure away, so this action needs no confirmation step of its own.
  if (state.agent && state.lastAnalysis && state.lastAnalysis.case_id) {
    const { startRun } = await import("./run.js");
    await startRun(state.lastAnalysis.case_id, state.agent.label);
    return;
  }

  await copyBriefToClipboard();
});

projectButton.addEventListener("click", () => renderChooser());
agentButton.addEventListener("click", () => askAboutAgent());

// Escape goes back (FR-036). No modal to dismiss, because there are none.
document.addEventListener("keydown", (event) => {
  if (event.key === "Escape" && state.project) {
    showInput();
  }
});

export function setProject(project) {
  state.project = project;
  projectButton.textContent = project ? project.name : "Choose a project";
  projectButton.title = project ? project.root : "";

  // The agent belongs to the project, not to the machine (FR-003), so switching projects
  // asks again.
  state.agent = null;
  agentButton.hidden = !project;

  if (project) loadAgent().then(showAgentInHeader);
}

/**
 * What the header says about the agent.
 *
 * "No agent" is a statement, not a warning: it is a supported way to work, and the button
 * is how a developer changes their mind either way.
 */
function showAgentInHeader() {
  agentButton.textContent = state.agent ? state.agent.label : "No agent";
  agentButton.title = state.agent
    ? [state.agent.command, ...(state.agent.args || [])].join(" ")
    : "Backstory will copy the brief instead. Click to choose an agent.";
}

/** Which agent this project uses, if any. Null is a supported answer. */
async function loadAgent() {
  try {
    const agent = await api("/api/agent");
    state.agent = agent.configured;
    state.detectedAgents = agent.detected || [];
    return agent;
  } catch {
    // No agent is the state the product is required to work in, so a failure to ask is
    // simply that state.
    state.agent = null;
    state.detectedAgents = [];
    return null;
  }
}

/**
 * The agent question.
 *
 * On first run it is asked once, after the project is chosen (Section 3.1), and it can be
 * skipped. Afterwards it is a settings screen reached from the header. Either way the
 * answer is the developer's: nothing is configured for them.
 */
export async function askAboutAgent({ firstRun = false } = {}) {
  const [{ renderAgentChooser }] = await Promise.all([
    import("./render/agent.js"),
    loadAgent(),
  ]);

  show(renderAgentChooser(state.agent, state.detectedAgents, (chosen) => {
    state.agent = chosen;

    // Answered, however they answered. A developer who skipped has configured "none",
    // which is a supported way to work rather than an unfinished setup — so they are not
    // asked again.
    try {
      localStorage.setItem("backstory.agent-asked", "yes");
    } catch {
      // Private browsing, or storage turned off. Being asked twice is a small cost and
      // not a reason to fail.
    }

    showInput();
  }, { firstRun }));
}

/**
 * Whether to ask the agent question at all.
 *
 * Asked once. A developer who answered — including one who skipped — has configured
 * "none", which is a supported way to work rather than an unfinished setup, so they are
 * not asked again. The header button is how anyone changes their mind.
 */
export function shouldAskAboutAgent() {
  if (state.agent) return false;

  try {
    return localStorage.getItem("backstory.agent-asked") !== "yes";
  } catch {
    // Storage turned off. Asking is the safer failure: it is one screen with a Skip on
    // it, and never asking would hide the feature entirely.
    return true;
  }
}

/**
 * The heartbeat.
 *
 * This is Principle IV's compliance, not a health check: the host exits when nobody has
 * called for a while, so closing the tab stops the process. Without it Backstory would
 * be a thing that runs when the developer is not looking, which is the first thing the
 * constitution rules out.
 */
setInterval(() => {
  api("/api/heartbeat", { method: "POST" }).catch(() => {});
}, 5000);

async function start() {
  try {
    const projects = await api("/api/projects");

    if (projects.current) {
      const known = projects.projects.find((p) => p.root === projects.current);
      setProject(known || { name: projects.current, root: projects.current });
      showInput();
      return;
    }
  } catch {
    // Falls through to the chooser, which is the right place to be when the host
    // could not tell us anything.
  }

  renderChooser();
}

start();
