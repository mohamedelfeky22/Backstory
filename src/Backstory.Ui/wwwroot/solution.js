// Screen 3: what changed, and why.
//
// Section 6.4's design goal is that a developer who did not watch the agent work can read
// this and understand both what was wrong and what changed, in under a minute. So it is
// ordered as a result rather than as a transcript: one line, then the diffs, then the
// agent's own words. The output panel is behind a link, not in front of the answer.
//
// Everything here is captured text. The diffs came from Git, the explanation came from a
// program that was handed the developer's source, and the paths came from a stack trace.
// All of it renders through text.js, which is why nothing in this file builds markup.

import { el, box, withRedactionChips } from "./render/text.js";
import { renderDiff } from "./render/diff.js";
import { openInEditor } from "./render/openin.js";
import { api, show, state, showInput } from "./app.js";

/**
 * Where each kind of absence is rendered.
 *
 * The same rule the analysis view follows — a notice sits where the missing content would
 * have been, never in a footer — with its own table, because these are things a *run* did
 * not produce rather than caps the analysis hit while reading a repository.
 */
const PLACEMENT = {
  summary: ["run_incomplete"],
  changes: ["no_changes", "diff_unavailable", "diff_too_large"],
  explanation: ["no_explanation"],
  output: ["output_dropped"],
};

function noticesFor(solution, section) {
  const kinds = PLACEMENT[section] || [];
  const found = (solution.notices || []).filter((n) => kinds.includes(n.kind));

  if (found.length === 0) return null;

  const list = box("div", "notices");
  for (const notice of found) list.appendChild(el("p", "notice", notice.message));
  return list;
}

/** Anything the table above does not know about. Visible and misplaced beats invisible. */
function unplaced(solution) {
  const known = new Set(Object.values(PLACEMENT).flat());
  const rest = (solution.notices || []).filter((n) => !known.has(n.kind));

  if (rest.length === 0) return null;

  const list = box("div", "notices");
  for (const notice of rest) list.appendChild(el("p", "notice", notice.message));
  return list;
}

const OUTCOME_CLASS = {
  completed: "outcome-good",
  failed: "outcome-bad",
  stopped: "outcome-warn",
  failed_to_start: "outcome-bad",
};

/**
 * Where to open the file: the first line the run actually changed.
 *
 * US2/AC4 says the file opens *at the changed line*, and the diff already knows: a hunk
 * header reads `@@ -old,count +new,count @@`, and the `+` side is the line number in the
 * file as it is now. Opening at line 1 makes the developer hunt for the change they just
 * read about two inches higher up the page.
 *
 * Falls back to 1 for a created file, which has no diff and where the top is the change.
 */
function firstChangedLine(file) {
  if (!file.diff) return 1;

  const hunk = /^@@ -\d+(?:,\d+)? \+(\d+)/m.exec(file.diff);
  if (!hunk) return 1;

  const start = parseInt(hunk[1], 10);
  if (!Number.isFinite(start) || start < 1) return 1;

  // The hunk starts a few lines of context above the change. Walking to the first `+` or
  // `-` line lands on the edit rather than near it.
  const lines = file.diff.slice(hunk.index).split("\n").slice(1);
  let line = start;

  for (const text of lines) {
    if (text.startsWith("+") || text.startsWith("-")) return line;
    if (text.startsWith("@@")) break;
    line++;
  }

  return start;
}

function changedFile(file) {
  const panel = box("section", "changed-file");

  const head = box("div", "changed-head");
  head.appendChild(withRedactionChips(file.path, "changed-path"));

  if (file.is_new) {
    head.appendChild(el("span", "chip chip-new", "new file"));
  }

  head.appendChild(el("span", "changed-count",
    "+" + file.lines_added + " −" + file.lines_removed));

  // Opening a file is the browser and the operating system launching an editor.
  // Backstory starts nothing — the same reasoning that has the host print its URL
  // instead of opening a browser.
  const open = el("button", "ghost", "Open in editor");
  open.type = "button";
  open.addEventListener("click", () => openInEditor(file.absolute_path, firstChangedLine(file)));
  head.appendChild(open);

  panel.appendChild(head);

  if (file.is_new) {
    panel.appendChild(el("p", "muted", "Created during this run."));
  } else if (file.diff) {
    panel.appendChild(renderDiff(file.diff));
  }

  return panel;
}

/** The result of one run. */
export function renderSolution(solution, runOutput) {
  const page = box("div", "solution");

  const back = el("button", "ghost", "← Back to the analysis");
  back.type = "button";
  back.addEventListener("click", () => {
    if (state.lastCaseId !== null) return showInput();
    return showInput();
  });
  page.appendChild(back);

  // One line at the top: what was wrong and what was done. Composed by Backstory from
  // facts it holds — never from the agent's prose.
  page.appendChild(el("h1", "solution-summary", solution.summary));

  const run = solution.run;
  page.appendChild(el("p", "solution-run " + (OUTCOME_CLASS[run.outcome] || ""),
    run.agent_label + " · " + run.outcome.replace(/_/g, " ")
      + (run.exit_code === null || run.exit_code === undefined ? "" : " (exit " + run.exit_code + ")")
      + " · " + run.estimated_tokens + " tokens sent"
      + (run.redaction_count > 0 ? " · " + run.redaction_count + " redacted" : "")));

  const summaryNotices = noticesFor(solution, "summary");
  if (summaryNotices) page.appendChild(summaryNotices);

  // What changed, read from disk rather than claimed by the agent.
  page.appendChild(el("h2", null, "What changed"));

  const changeNotices = noticesFor(solution, "changes");
  if (changeNotices) page.appendChild(changeNotices);

  for (const file of solution.changed_files || []) {
    page.appendChild(changedFile(file));
  }

  if ((solution.changed_files || []).length > 0) {
    page.appendChild(el("p", "muted",
      "These are the files that differ from before the run. If you edited something "
        + "yourself while it worked, it is here too — Backstory reports the window, not the author."));
  }

  // The agent's own words, as prose.
  page.appendChild(el("h2", null, "What the agent said"));

  const explanationNotices = noticesFor(solution, "explanation");
  if (explanationNotices) page.appendChild(explanationNotices);

  if (solution.explanation) {
    page.appendChild(withRedactionChips(solution.explanation, "explanation"));
  }

  const outputNotices = noticesFor(solution, "output");
  if (outputNotices) page.appendChild(outputNotices);

  const rest = unplaced(solution);
  if (rest) page.appendChild(rest);

  page.appendChild(actions(solution, runOutput));

  return page;
}

/** Open in IDE, ask a follow-up, mark solved, discard — Section 6.4. */
function actions(solution, runOutput) {
  const bar = box("div", "solution-actions");
  const note = el("p", "muted", "");

  const followUp = el("textarea", "follow-up");
  followUp.placeholder = "Hand it back with a note…";
  followUp.rows = 2;

  const send = el("button", "primary", "Ask a follow-up");
  send.type = "button";
  send.addEventListener("click", async () => {
    const text = followUp.value.trim();

    if (!text) {
      note.textContent = "A follow-up needs something to say.";
      return;
    }

    send.disabled = true;
    note.textContent = "Handing it back…";

    try {
      // A new run, not a resumed conversation. The note travels in the next brief,
      // inside the untrusted-content boundary like everything else it carries.
      const { watchRun } = await import("./run.js");
      await watchRun(solution.run.id, solution.run.agent_label, text);
    } catch (error) {
      note.textContent = error.message;
      send.disabled = false;
    }
  });

  const solved = el("button", "ghost", "Mark solved");
  solved.type = "button";
  solved.addEventListener("click", async () => {
    try {
      await api("/api/cases/" + solution.case_id + "/solved", { method: "POST" });
      note.textContent = "Marked solved.";
      solved.disabled = true;
    } catch (error) {
      note.textContent = error.message;
    }
  });

  // Discard closes the result and nothing else. It never undoes the agent's edits —
  // Backstory cannot write to your source — and it leaves the run in the record,
  // because what was sent stays retrievable.
  const discard = el("button", "ghost", "Discard");
  discard.type = "button";
  discard.addEventListener("click", () => showInput());

  const output = el("button", "ghost", "Show the agent's output");
  output.type = "button";
  output.addEventListener("click", () => {
    const panel = document.getElementById("solution-output");
    if (panel) panel.hidden = !panel.hidden;
  });

  bar.appendChild(followUp);

  const row = box("div", "solution-row", send, solved, discard, output);
  bar.appendChild(row);
  bar.appendChild(note);

  if (runOutput) {
    const panel = el("pre", "activity-raw", runOutput);
    panel.id = "solution-output";
    panel.hidden = true;
    bar.appendChild(panel);
  }

  return bar;
}

/** Fetches a finished run's result and shows it. */
export async function showSolution(runId, runOutput) {
  try {
    const solution = await api("/api/run/" + runId + "/solution");
    show(renderSolution(solution, runOutput));
  } catch (error) {
    show(box("div", "failure", el("p", null, error.message)));
  }
}
