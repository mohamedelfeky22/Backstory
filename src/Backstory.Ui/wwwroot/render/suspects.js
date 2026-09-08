// The ranked list, and the reasons behind every rank.
//
// FR-013 and AC-5: a suspect that shows a score without the signals that produced it is
// a confidence value wearing a disguise, and the whole design of Week 2's ranking
// exists so that this list can be read rather than trusted.

import { el, box } from "./text.js";
import { renderWindow } from "./source.js";
import { noticesFor } from "./notices.js";
import { openInEditor } from "./openin.js";

/** Human wording for the signal kinds the ranker emits. */
const SIGNAL_LABEL = {
  failing_line_in_working_diff: "you changed this line",
  file_has_uncommitted_changes: "uncommitted changes",
  resolves_into_project: "your code",
  committed_within_24h: "changed recently",
  solved_before_in_project: "solved here before",
  dependency_changed_since_commit: "dependencies changed",
};

export function renderSuspects(result, caps) {
  const section = box("section", "suspects");
  section.appendChild(el("h2", null, "Suspects"));

  if (result.suspects.length === 0) {
    section.appendChild(el("p", "muted",
      result.resolved_count === 0
        ? "No frame resolved to a file in this project, so there is nothing to rank."
        : "No suspect scored above zero."));
    return section;
  }

  const windows = new Map(result.windows.map((w) => [w.frame_ordinal, w]));

  result.suspects.forEach((suspect, index) => {
    section.appendChild(renderSuspect(suspect, windows.get(suspect.frame_ordinal), index === 0));
  });

  // A window that was not read because a cap fired is explained beside the suspects
  // whose source is missing, not in a footer.
  const missing = noticesFor(caps, "windows");
  if (missing) section.appendChild(missing);

  return section;
}

function renderSuspect(suspect, window, expanded) {
  // <details> rather than a click handler: the top suspect is open by default (FR-014),
  // the rest open on click, and none of it needs script or state to work.
  const item = document.createElement("details");
  item.className = "suspect";
  item.open = expanded;

  const summary = document.createElement("summary");
  summary.appendChild(el("span", "suspect-rank", suspect.rank));
  summary.appendChild(el("span", "suspect-symbol", suspect.symbol));
  summary.appendChild(el("span", "suspect-score", suspect.score));
  item.appendChild(summary);

  const where = box("div", "suspect-path");
  where.appendChild(el("span", null, suspect.path + ":" + suspect.line));

  // The developer has read the failing line and wants to be in it. This is the shortest
  // path from "here is what happened" to "here is where", and it is a link the browser
  // hands to the operating system rather than anything Backstory launches.
  const open = openInEditor(suspect.path, suspect.line);
  if (open) where.appendChild(open);

  item.appendChild(where);

  const signals = box("ul", "signals");
  for (const signal of suspect.signals) {
    const chip = box("li", "signal");
    chip.appendChild(el("span", "chip", SIGNAL_LABEL[signal.kind] || signal.kind));
    chip.appendChild(el("span", "signal-detail", signal.detail));
    chip.appendChild(el("span", "signal-weight", "+" + signal.weight));
    signals.appendChild(chip);
  }

  item.appendChild(signals);

  if (window) {
    item.appendChild(renderWindow(window));
  } else {
    // FR-021: an absence states its reason where the content would have been.
    item.appendChild(el("p", "muted", "Source was not read for this frame."));
  }

  return item;
}
