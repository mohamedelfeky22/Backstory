// The analysis document, as one scrollable page.
//
// FR-011: never tabs. There is one problem here, and splitting it across tabs hides the
// very connections the developer needs to see — the failing line and the diff that
// touches it are the same fact told twice.

import { el, box, fill, withRedactionChips } from "./text.js";
import { renderSuspects } from "./suspects.js";
import { renderGit } from "./git.js";

const UNRESOLVED_REASON = {
  no_file_info: "the trace carried no file for this frame",
  not_in_project: "that file is not in this project",
  ambiguous: "two files matched and Backstory will not guess between them",
  file_unreadable: "the file could not be read",
};

export function renderAnalysis(result) {
  const page = box("div", "analysis");

  page.appendChild(header(result));

  if (result.prior_occurrence) {
    page.appendChild(prior(result.prior_occurrence));
  }

  page.appendChild(renderSuspects(result));

  const git = renderGit(result);
  if (git) page.appendChild(git);

  page.appendChild(frames(result));
  page.appendChild(notices(result));
  page.appendChild(raw(result));
  page.appendChild(redaction(result));

  return page;
}

function header(result) {
  const head = box("header", "analysis-header");

  if (result.error) {
    head.appendChild(el("h1", "error-type", result.error.type));
    head.appendChild(withRedactionChips(result.error.message, "error-message"));
  } else {
    head.appendChild(el("h1", "error-type", "No exception recognised"));
    head.appendChild(el("p", "muted",
      "Backstory could not find an error header in that text. Anything below came from "
      + "path references it found."));
  }

  head.appendChild(el("p", "muted",
    result.resolved_count + " of " + result.frames.length + " frames resolved into this project"));

  return head;
}

function prior(occurrence) {
  const note = box("section", "prior");
  const solved = occurrence.status === "solved";

  note.appendChild(el("p", "prior-line",
    "Seen here before — " + occurrence.occurrence_count + " time"
    + (occurrence.occurrence_count === 1 ? "" : "s")
    + ", first on " + (occurrence.first_seen_at || "").slice(0, 10)
    + (solved ? ", and marked solved." : ".")));

  return note;
}

/** Framework frames collapsed, the developer's own always visible (FR-017). */
function frames(result) {
  const section = box("section", "frames");
  section.appendChild(el("h2", null, "Frames"));

  const mine = result.frames.filter((f) => f.is_user_code);
  const theirs = result.frames.filter((f) => !f.is_user_code);

  const list = box("ul", "frame-list");
  for (const frame of mine) list.appendChild(frameRow(frame));
  section.appendChild(list);

  if (theirs.length > 0) {
    const disclosure = document.createElement("details");
    disclosure.className = "framework-frames";

    const summary = document.createElement("summary");
    summary.textContent = theirs.length + " framework frame" + (theirs.length === 1 ? "" : "s");
    disclosure.appendChild(summary);

    const rest = box("ul", "frame-list");
    for (const frame of theirs) rest.appendChild(frameRow(frame));
    disclosure.appendChild(rest);

    section.appendChild(disclosure);
  }

  return section;
}

function frameRow(frame) {
  const row = box("li", "frame");
  row.appendChild(el("span", "frame-symbol", frame.symbol));

  if (frame.resolved_path) {
    row.appendChild(el("span", "frame-path", frame.resolved_path + ":" + frame.line));
  } else {
    // Every unresolved frame says why. Principle VII, and the difference between a
    // result and a hole.
    const reason = UNRESOLVED_REASON[frame.unresolved_reason] || frame.unresolved_reason;
    row.appendChild(el("span", "frame-unresolved", reason));
  }

  return row;
}

/** Every cap that fired, stated rather than left as a silent gap. */
function notices(result) {
  if (result.notices.length === 0) {
    return document.createComment("no caps fired");
  }

  const section = box("section", "notices");
  section.appendChild(el("h2", null, "What was left out"));

  const list = box("ul", "notice-list");
  for (const notice of result.notices) {
    list.appendChild(el("li", "notice", notice.detail));
  }

  section.appendChild(list);
  return section;
}

/** The original text, collapsed, so the developer can check us (FR-020). */
function raw(result) {
  const disclosure = document.createElement("details");
  disclosure.className = "raw";

  const summary = document.createElement("summary");
  summary.textContent = "What you pasted";
  disclosure.appendChild(summary);

  disclosure.appendChild(withRedactionChips(result.raw_input, "raw-text"));
  return disclosure;
}

/** Stated even when zero, so "nothing withheld" is an answer rather than a silence. */
function redaction(result) {
  const count = result.redaction.count;

  return el("p", "redaction-summary",
    count === 0
      ? "Nothing was redacted."
      : count + " value" + (count === 1 ? "" : "s") + " redacted before this was shown.");
}
