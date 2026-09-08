// A unified diff, rendered.
//
// Research R6: the analysis already produces this text, and every diff library worth
// taking would first want to *produce* a diff — which Git already did, more accurately
// than a JavaScript implementation would. Classifying lines that are already in the
// right shape is the part we actually need, and it is this file.

import { el, box } from "./text.js";

const KIND = {
  "@": "diff-hunk",
  "+": "diff-add",
  "-": "diff-remove",
  "\\": "diff-note",
};

/** The whole diff for one file. */
export function renderDiff(diff) {
  const body = box("div", "diff");

  for (const raw of String(diff).split("\n")) {
    const line = raw.replace(/\r$/, "");

    // File headers repeat what the section heading already says.
    if (line.startsWith("diff --git ") || line.startsWith("index ")
        || line.startsWith("--- ") || line.startsWith("+++ ")) {
      continue;
    }

    if (line.length === 0) continue;

    const kind = line[0] === "@" && line.startsWith("@@") ? "diff-hunk" : KIND[line[0]] || "diff-context";
    body.appendChild(el("div", "diff-line " + kind, line));
  }

  return body;
}
