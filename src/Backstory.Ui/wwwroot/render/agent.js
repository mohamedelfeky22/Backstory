// Which agent you use, or none.
//
// Section 3.1 asks this once, on first run, "from a list of detected CLIs on the machine,
// with a manual option" — and it can be skipped. Skipping is not a lesser path: AC-11
// makes "fully usable with no agent configured" a release criterion, so the developer who
// skips gets the whole product with Copy brief as its primary action.
//
// Nothing is configured automatically. The list below is what was found on this machine;
// a profile Backstory chose is a profile the developer did not, and FR-005 says the
// configured command is run exactly as given.

import { el, box, fill } from "./text.js";

/**
 * The question, and the form behind it.
 *
 * @param onDone called when the developer has answered — configured, changed, removed or
 *   skipped. Supplied by the caller, because a renderer that navigates is doing two jobs.
 * @param options.firstRun softens the wording and offers Skip, which the settings view
 *   does not need.
 */
export function renderAgentChooser(agent, detected, onDone, { firstRun = false } = {}) {
  const page = box("div", "chooser agent-chooser");

  page.appendChild(el("h1", null, firstRun ? "Which AI agent do you use?" : "Your agent"));

  page.appendChild(el(
    "p",
    "muted",
    firstRun
      ? "Backstory hands the agent a brief and shows you what it did. You can skip this — "
        + "without an agent the button copies the brief instead, and everything else works the same."
      : "Backstory runs this command and renders its work. It is run exactly as written: "
        + "no arguments are added, and it is never run through a shell.",
  ));

  const status = el("p", "muted", "");

  if (agent) {
    page.appendChild(current(agent, status, onDone));
  }

  page.appendChild(detectedList(detected, status, onDone));
  page.appendChild(manual(agent, status, onDone));
  page.appendChild(status);

  if (firstRun) {
    const skip = el("button", "ghost", "Skip — I will copy the brief myself");
    skip.type = "button";
    skip.addEventListener("click", () => onDone(null));
    page.appendChild(skip);
  }

  return page;
}

/** What is configured now, and how to stop using it. */
function current(agent, status, onDone) {
  const panel = box("section", "agent-current");

  panel.appendChild(el("h2", null, "Configured"));
  panel.appendChild(el("p", "agent-label", agent.label));
  panel.appendChild(el("p", "agent-command", [agent.command, ...(agent.args || [])].join(" ")));

  panel.appendChild(el(
    "p",
    "muted",
    agent.stdin
      ? "The brief goes to the agent on standard input."
      : "The brief is passed as one of the arguments above.",
  ));

  const remove = el("button", "ghost", "Use no agent");
  remove.type = "button";
  remove.addEventListener("click", async () => {
    status.textContent = "Removing…";

    try {
      const { api } = await import("../app.js");
      await api("/api/agent", { method: "DELETE" });
      onDone(null);
    } catch (error) {
      status.textContent = error.message;
    }
  });

  panel.appendChild(remove);
  return panel;
}

/** The agents actually present on this machine. */
function detectedList(detected, status, onDone) {
  const panel = box("section", "agent-detected");

  if (!detected || detected.length === 0) {
    // Absent rather than an empty-state card, the same rule the recent-case list follows.
    return panel;
  }

  panel.appendChild(el("h2", null, "Found on this machine"));

  for (const entry of detected) {
    const row = document.createElement("button");
    row.type = "button";
    row.className = "known-project";
    row.appendChild(el("span", "known-name", entry.label));
    row.appendChild(el("span", "known-root", entry.command));

    row.addEventListener("click", () => save({
      label: entry.label,
      command: entry.command,
      args: entry.args || [],
      stdin: true,
    }, status, onDone));

    panel.appendChild(row);
  }

  return panel;
}

/** The free-form option, for an agent Backstory has never heard of. */
function manual(agent, status, onDone) {
  const panel = box("section", "agent-manual");

  panel.appendChild(el("h2", null, agent ? "Use a different command" : "Or enter your own"));

  const label = field("Name", "text", agent ? agent.label : "");
  const command = field("Command", "text", agent ? agent.command : "");
  const args = field("Arguments (one per line)", "textarea", agent ? (agent.args || []).join("\n") : "");
  const cwd = field("Working directory", "text", agent && agent.cwd ? agent.cwd : "{project_root}");

  panel.appendChild(label.row);
  panel.appendChild(command.row);
  panel.appendChild(args.row);
  panel.appendChild(cwd.row);

  panel.appendChild(el(
    "p",
    "muted",
    "The brief goes to the agent on standard input by default — which keeps it out of the "
      + "machine's process list, where a command-line argument would be readable. Put {brief} "
      + "or {brief_path} among the arguments if your agent needs it there instead.",
  ));

  const save_ = el("button", "primary", "Use this agent");
  save_.type = "button";
  save_.addEventListener("click", () => save({
    label: label.input.value.trim(),
    command: command.input.value.trim(),
    args: args.input.value.split("\n").map((a) => a.trim()).filter(Boolean),
    cwd: cwd.input.value.trim() || undefined,
    stdin: true,
  }, status, onDone));

  panel.appendChild(save_);
  return panel;
}

function field(labelText, kind, value) {
  const row = box("label", "agent-field");
  row.appendChild(el("span", null, labelText));

  const input = document.createElement(kind === "textarea" ? "textarea" : "input");
  if (kind !== "textarea") input.type = "text";
  input.className = "agent-input";
  input.value = value || "";
  if (kind === "textarea") input.rows = 3;

  row.appendChild(input);
  return { row, input };
}

/**
 * Stores it, or says exactly why it cannot be used.
 *
 * Validation happens here, when the developer is configuring — not later, when they are
 * trying to fix a crash (FR-006). The words come from the host, which owns the rules.
 */
async function save(profile, status, onDone) {
  status.textContent = "Checking…";

  try {
    const { api } = await import("../app.js");
    const saved = await api("/api/agent", { method: "POST", body: JSON.stringify(profile) });
    onDone(saved);
  } catch (error) {
    status.textContent = error.message;
  }
}
