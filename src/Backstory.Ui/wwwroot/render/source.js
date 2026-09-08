// A source window, with the failing line marked.
//
// AC-3 and the second half of the demo: the developer's own code, the line that threw
// picked out from the ones around it, read-only and syntax-coloured.

import { el, box } from "./text.js";
import { highlightLine } from "./highlight.js";

export function renderWindow(window) {
  const table = box("div", "source");

  for (const line of window.lines) {
    const failing = line.number === window.focus_line;
    const row = box("div", "source-row" + (failing ? " source-failing" : ""));

    row.appendChild(el("span", "source-gutter", failing ? "\u25b6" : ""));
    row.appendChild(el("span", "source-number", line.number));

    const code = el("span", "source-code");
    code.appendChild(highlightLine(line.text));
    row.appendChild(code);

    table.appendChild(row);
  }

  return table;
}
