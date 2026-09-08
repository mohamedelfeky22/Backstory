// The only place captured text becomes something on screen.
//
// Week 2 established that captured content is data and never instruction, aimed at an
// agent reading a Markdown brief. A screen is the same rule with a second reading: it
// is also never markup. A stack trace carrying <img src=x onerror=...>, a commit
// message carrying a script tag, an author name or a file path carrying either — all of
// it now arrives somewhere that could act on it.
//
// textContent is not a sanitiser and does not need to be: it does not parse. There is
// no escaping to get subtly wrong and no allowlist to fall behind. Everything that
// renders captured text goes through here, and RenderSafetyTests asserts that no
// markup-parsing assignment appears anywhere in this directory — on the word, which is
// why this comment does not spell it.

/** An element carrying text that came from outside. */
export function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = String(text);
  return node;
}

/** An element built from trusted parts, with no text of its own. */
export function box(tag, className, ...children) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  for (const child of children) {
    if (child) node.appendChild(child);
  }
  return node;
}

/** Replaces everything inside a node. */
export function fill(node, ...children) {
  node.replaceChildren(...children.filter(Boolean));
  return node;
}

/**
 * A masked secret, rendered as something you can see.
 *
 * Principle VIII again: a redaction the developer cannot see is indistinguishable from
 * text that was never there, and they would be reading source that does not match what
 * is on disk without knowing why. The redactor already replaced the value with
 * "[redacted: kind]"; this turns those markers into visible chips wherever they appear
 * in a line, leaving the rest of the line as text.
 */
const REDACTION = /\[redacted: ([a-z_]+)\]/g;

/**
 * Splits text into the parts that are text and the parts that were withheld.
 *
 * Exported because a chip is not always built the same way. A commit message renders its
 * surviving text as plain nodes; a source line renders it through the highlighter. Both
 * need the same answer to "where are the markers", and neither should be reimplementing
 * the pattern — a second copy that drifted would leave one surface showing a raw marker
 * where the other showed a chip.
 *
 * Returns entries of `{ text }` or `{ kind }`, in order.
 */
export function redactionSegments(text) {
  const segments = [];
  const source = String(text);
  let last = 0;

  for (const match of source.matchAll(REDACTION)) {
    if (match.index > last) {
      segments.push({ text: source.slice(last, match.index) });
    }
    segments.push({ kind: match[1] });
    last = match.index + match[0].length;
  }

  if (last < source.length) {
    segments.push({ text: source.slice(last) });
  }

  return segments;
}

/** One masked value, named. Never a gap, and never silently dropped. */
export function redactionChip(kind) {
  return el("span", "chip chip-redacted", kind.replace(/_/g, " "));
}

export function withRedactionChips(text, className) {
  const node = document.createElement("span");
  if (className) node.className = className;

  for (const segment of redactionSegments(text)) {
    node.appendChild(segment.kind
      ? redactionChip(segment.kind)
      : document.createTextNode(segment.text));
  }

  return node;
}
