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

export const state = {
  project: null,
  lastAnalysis: null,
  lastText: null,

  // Set only when the analysis on screen came from a stored case. The brief is then
  // composed from the case's own input rather than from the text we were handed back,
  // which has already been through the redactor — see the pinned action below.
  lastCaseId: null,

  pending: null,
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
    show(renderAnalysis(result, renderChooser));

    pinned.hidden = false;
    pinnedNote.textContent = "";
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
    show(renderAnalysis(result, renderChooser));
    pinned.hidden = false;
  } catch (error) {
    show(box("div", "failure", el("p", null, error.message)));
  }
}

/** The pinned action. With no agent it copies the brief — Section 6.5. */
copyBrief.addEventListener("click", async () => {
  pinnedNote.textContent = "Composing…";

  try {
    // A reopened case sends its id, not its text. What came back from the host is the
    // redacted raw input — composing a brief from that would hand the agent text with
    // "[redacted: api_key]" baked in where the case's own stored input would have been
    // redacted once, cleanly, by the pipeline. The endpoint accepts case_id for exactly
    // this reason.
    const brief = await api("/api/brief", {
      method: "POST",
      body: JSON.stringify(state.lastCaseId === null
        ? { text: state.lastText }
        : { case_id: state.lastCaseId }),
    });

    await navigator.clipboard.writeText(brief.markdown);

    pinnedNote.textContent = brief.within_budget
      ? "Copied — about " + brief.estimated_tokens + " tokens."
      : "Copied — about " + brief.estimated_tokens + " tokens, over the " + brief.budget + " budget.";
  } catch (error) {
    pinnedNote.textContent = error.message;
  }
});

projectButton.addEventListener("click", () => renderChooser());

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
