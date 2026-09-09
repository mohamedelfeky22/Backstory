// The analysis document, as one scrollable page.
//
// FR-011: never tabs. There is one problem here, and splitting it across tabs hides the
// very connections the developer needs to see — the failing line and the diff that
// touches it are the same fact told twice.

import { el, box, withRedactionChips } from "./text.js";
import { renderSuspects } from "./suspects.js";
import { renderGit } from "./git.js";
import { collect, noticesFor, unplaced } from "./notices.js";
import { renderRootOffer } from "./roots.js";
import { openInEditor } from "./openin.js";

const UNRESOLVED_REASON = {
  no_file_info: "the trace carried no file for this frame",
  not_in_project: "that file is not in this project",
  ambiguous: "two files matched and Backstory will not guess between them",
  file_unreadable: "the file could not be read",
};

/**
 * The document, as a page.
 *
 * @param onChooseRoot called with a directory the trace pointed at, when the developer
 *   asks to look for the project there. Supplied by app.js, which owns the screens; a
 *   renderer that navigates is a renderer doing two jobs.
 */
export function renderAnalysis(result, onChooseRoot) {
  const page = box("div", "analysis");
  const caps = collect(result);

  page.appendChild(header(result));

  // Before the evidence, because when nothing resolved there is no evidence and this is
  // the only thing on screen worth acting on.
  const offer = onChooseRoot ? renderRootOffer(result, onChooseRoot) : null;
  if (offer) page.appendChild(offer);

  if (result.prior_occurrence) {
    page.appendChild(prior(result.prior_occurrence));
  }

  page.appendChild(renderSuspects(result, caps));

  const git = renderGit(result, caps);
  if (git) page.appendChild(git);

  page.appendChild(frames(result, caps));
  page.appendChild(raw(result, caps));
  page.appendChild(redaction(result));

  // Anything the placement table does not know about. Visible and in the wrong place
  // beats invisible: see notices.js.
  const rest = unplaced(caps);
  if (rest) page.appendChild(rest);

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

/**
 * This happened before, and here is what fixed it.
 *
 * Rendered above the suspects, which is to say before the agent is offered — AC-12's
 * whole point is that a developer sees the prior resolution rather than paying an agent
 * to rediscover it.
 *
 * An unsolved prior is never dressed as a resolution (FR-037): it says the error has been
 * seen and nothing more, because "we have met this before and never fixed it" is a
 * different and much weaker statement than "this is what fixed it".
 */
function prior(occurrence) {
  const note = box("section", "prior");
  const solved = occurrence.status === "solved";

  note.appendChild(el("p", "prior-line",
    "Seen here before — " + occurrence.occurrence_count + " time"
    + (occurrence.occurrence_count === 1 ? "" : "s")
    + ", first on " + (occurrence.first_seen_at || "").slice(0, 10)
    + (solved ? ", and marked solved." : ".")));

  if (!solved) return note;

  const changed = occurrence.changed_files || [];

  if (changed.length > 0) {
    note.appendChild(el("p", "prior-heading", "What changed when it was fixed"));

    const list = box("ul", "prior-files");
    for (const path of changed) {
      // A path out of a stack trace or a diff is captured text like any other.
      list.appendChild(box("li", null, withRedactionChips(path, "prior-path")));
    }
    note.appendChild(list);
  }

  if (occurrence.resolution) {
    note.appendChild(el("p", "prior-heading", "What the agent said"));

    // The previous agent's own words, quoted. Never summarised, and never markup.
    note.appendChild(withRedactionChips(occurrence.resolution, "prior-resolution"));
  } else if (changed.length === 0) {
    note.appendChild(el("p", "muted",
      "No record was kept of what fixed it — the case was marked solved before any run finished."));
  }

  return note;
}

/** Framework frames collapsed, the developer's own always visible (FR-017). */
function frames(result, caps) {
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

  // The frame cap fired here, at the end of the list it cut. A developer looking for a
  // frame that is not here needs to know the list stopped rather than that the frame
  // did not resolve.
  const cut = noticesFor(caps, "frames");
  if (cut) section.appendChild(cut);

  return section;
}

function frameRow(frame) {
  const row = box("li", "frame");
  row.appendChild(el("span", "frame-symbol", frame.symbol));

  if (frame.resolved_path) {
    row.appendChild(el("span", "frame-path", frame.resolved_path + ":" + frame.line));

    const open = openInEditor(frame.resolved_path, frame.line);
    if (open) row.appendChild(open);
  } else {
    // Every unresolved frame says why. Principle VII, and the difference between a
    // result and a hole.
    const reason = UNRESOLVED_REASON[frame.unresolved_reason] || frame.unresolved_reason;
    row.appendChild(el("span", "frame-unresolved", reason));
  }

  return row;
}

/** The original text, collapsed, so the developer can check us (FR-020). */
function raw(result, caps) {
  const disclosure = document.createElement("details");
  disclosure.className = "raw";

  const summary = document.createElement("summary");
  summary.textContent = "What you pasted";
  disclosure.appendChild(summary);

  disclosure.appendChild(withRedactionChips(result.raw_input, "raw-text"));

  // A paste that was truncated says so against the text itself, where a developer
  // comparing this with their terminal will be looking.
  const trimmed = noticesFor(caps, "raw");
  if (trimmed) disclosure.appendChild(trimmed);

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
