// A source window, with the failing line marked.
//
// AC-3 and the second half of the demo: the developer's own code, the line that threw
// picked out from the ones around it, read-only and syntax-coloured.

import { el, box, redactionSegments, redactionChip } from "./text.js";
import { highlightLine } from "./highlight.js";

export function renderWindow(window) {
  const table = box("div", "source");

  for (const line of window.lines) {
    const failing = line.number === window.focus_line;
    const row = box("div", "source-row" + (failing ? " source-failing" : ""));

    row.appendChild(el("span", "source-gutter", failing ? "\u25b6" : ""));
    row.appendChild(el("span", "source-number", line.number));

    const code = el("span", "source-code");
    code.appendChild(sourceLine(line.text));
    row.appendChild(code);

    table.appendChild(row);
  }

  return table;
}

/**
 * One line of source: highlighted, with anything withheld shown as a chip.
 *
 * The redactor has already run, so a secret in the file arrives here as the marker text
 * rather than as the value. Rendering that marker through the highlighter would show it
 * as characters — accurate, and inconsistent with every other place a redaction appears
 * on this screen. Principle VII asks for a visible masked chip, and a developer reading
 * their own source is exactly who needs to see that the line on screen is not the line
 * on disk.
 */
function sourceLine(text) {
  const fragment = document.createDocumentFragment();

  for (const segment of redactionSegments(text)) {
    fragment.appendChild(segment.kind
      ? redactionChip(segment.kind)
      : highlightLine(segment.text));
  }

  return fragment;
}
