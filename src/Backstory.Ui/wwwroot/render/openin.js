// Opening a resolved file in the developer's editor.
//
// Backstory renders a link; the browser asks the developer whether to open it; the
// operating system launches the editor. Backstory itself starts nothing, which is what
// keeps this inside Principle VI — and it is the same shape as research R2, where the
// host prints its URL rather than launching a browser, for exactly this reason. If this
// ever becomes "spawn the editor from the host", it needs a constitutional amendment
// rather than a patch.
//
// Only ever built from a RESOLVED path. Those come from the project's own file index —
// a file that was found on disk inside the chosen root — and never from the pasted text.
// The distinction matters: file_ref on an unresolved frame is attacker-controlled, and
// putting that in a link would let a paste choose what the developer's editor opens.

import { el } from "./text.js";

/**
 * The scheme, as a fixed literal.
 *
 * Written out rather than composed so that the href ALWAYS begins with it. Whatever a
 * path contains, it lands after this prefix and cannot become a scheme of its own — so
 * the script-URL family is unreachable here by construction rather than by filtering.
 */
const SCHEME = "vscode://file/";

/** A link to one file and line, or null when there is nothing to point at. */
export function openInEditor(path, line) {
  if (!path) return null;

  // Through text.js like every other renderer: it is the one place a string becomes a
  // node, and an anchor is no exception just because its interesting part is an
  // attribute.
  const link = el("a", "open-in", "Open in editor");

  link.title = "Open this file at this line in VS Code";
  link.rel = "noreferrer";
  link.href = SCHEME + uriPath(path) + (line ? ":" + Number(line) : "");

  return link;
}

/**
 * A Windows path as the editor's URI wants it.
 *
 * Backslashes become forward slashes and the drive letter keeps its colon, which is why
 * this uses encodeURI rather than encodeURIComponent — the latter would escape both and
 * produce a path no editor resolves. The two characters encodeURI leaves alone that a
 * URI cannot carry are handled after it.
 */
function uriPath(path) {
  return encodeURI(String(path).replace(/\\/g, "/"))
    .replace(/#/g, "%23")
    .replace(/\?/g, "%3F");
}
