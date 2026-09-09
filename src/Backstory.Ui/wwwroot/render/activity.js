// The agent working, as compact labelled rows — and the raw stream beside them.
//
// Section 6.3 asks for tool calls and file reads shown as rows "rather than raw text",
// and the tempting reading of that is something that understands agent output. It must
// not be. This recognises a small fixed set of line shapes and falls through to a plain
// line for everything else, which is the same standing as the ranking signals: scored
// from a fixed set, never reasoned about (Principle I).
//
// The raw toggle is what makes that acceptable rather than merely defensible. If the
// labelling is wrong the developer sees exactly what the agent wrote, so a mis-labelled
// row is cosmetic. Principle VII's falsifiability applies to rendering too.
//
// A NOTE ON THE SECOND CLASSIFIER. Backstory.Agent has one of these in C#, used by
// ExplanationExtractor to find where the agent's prose begins. This one picks a CSS
// class. They are allowed to disagree: neither is a contract, and a row labelled
// "command" that the extractor read as prose costs nothing. What must not diverge is the
// text — and the text is never classified, only carried.

import { el, box, withRedactionChips } from "./text.js";

const READ = /^(read|reading|opened|opening|looking at|cat)\b/i;
const EDIT = /^(edit|editing|wrote|writing|created|creating|updated|updating|patched)\b/i;
const COMMAND = /^(\$|>|running|run:|exec|bash|sh -c)/i;
const DIFF = /^(@@|\+\+\+|---)/;
const PATHLIKE = /[\/\\].*\./;

/** What a line appears to be. Total, deterministic, and never certain. */
export function classify(line) {
  const text = line.trimStart();

  if (!text) return "line";
  if (DIFF.test(text)) return "diff";
  if (COMMAND.test(text)) return "command";
  if (EDIT.test(text) && PATHLIKE.test(text)) return "edit";
  if (READ.test(text) && PATHLIKE.test(text)) return "read";

  // The branch that runs most of the time, and the one that keeps this honest.
  return "line";
}

const LABEL = {
  read: "read",
  edit: "edit",
  command: "run",
  diff: "diff",
};

/**
 * One row.
 *
 * Agent output is captured text like any other — it arrived from a program, and a
 * program's output is not more trustworthy than a pasted stack trace. It goes through
 * the one module that turns text into nodes, and a secret in it renders as a chip
 * rather than as a gap.
 */
function row(line) {
  const kind = classify(line);
  const node = box("div", "activity-row activity-" + kind);

  if (LABEL[kind]) {
    node.appendChild(el("span", "activity-label", LABEL[kind]));
  }

  node.appendChild(withRedactionChips(line, "activity-text"));
  return node;
}

/**
 * The panel: rows, or the unfiltered stream.
 *
 * `dropped` is how many characters fell out of the 2 MB retention bound before what is
 * on screen. It renders where the missing output would have been, which is the rule the
 * analysis view already follows for every other absence — a count in a footer is a
 * silent truncation with extra steps.
 */
export function renderActivity(text, { raw = false, dropped = 0 } = {}) {
  const panel = box("div", "activity");

  if (dropped > 0) {
    panel.appendChild(el(
      "p",
      "notice",
      "Earlier output was dropped to stay inside the 2 MB this run may hold — "
        + dropped.toLocaleString() + " characters.",
    ));
  }

  if (raw) {
    // Exactly what the agent wrote, unlabelled and unwrapped. Still text, never markup.
    panel.appendChild(el("pre", "activity-raw", text));
    return panel;
  }

  const lines = text.split("\n");

  // A trailing empty string is the newline at the end, not a blank row.
  if (lines.length > 0 && lines[lines.length - 1] === "") lines.pop();

  for (const line of lines) {
    panel.appendChild(row(line));
  }

  return panel;
}
