// Every cap that fired, rendered where the missing content would have been.
//
// FR-021 and Principle VII. A footer listing "3 notices" is a silent truncation with
// extra steps: the developer reads a frame list, does not see the frame they are looking
// for, and concludes Backstory could not resolve it — when in fact the list was cut.
// The notice belongs at the cut, where the question is being asked.
//
// The placement table below is exhaustive on purpose. A CapKind with no home would
// render as nothing at all, which is the exact failure this file exists to prevent, so
// anything unplaced falls through to a section of its own rather than disappearing —
// and RenderNoticeTests asserts every kind the domain can emit is named here.

import { el, box } from "./text.js";

/** Where each cap is rendered. Keyed by section, because that is how it is read. */
export const PLACEMENT = {
  // What you pasted, and how much of it survived the capture stage.
  raw: ["total_input", "line_length"],

  // The frame list, cut at the cap.
  frames: ["frame_count"],

  // The source windows, which is where a window that was not read is missed.
  windows: ["window_count", "file_size"],

  // Git evidence: the stage ran out of time, or one file's history was longer than
  // the cap, or a diff was too large to carry.
  git: ["git_stage_budget", "commit_history", "diff_size"],
};

/** Every cap kind that has somewhere to go. */
const PLACED = new Set(Object.values(PLACEMENT).flat());

/** Groups a document's notices by the cap that fired. */
export function collect(result) {
  const byKind = new Map();

  for (const notice of result.notices || []) {
    const existing = byKind.get(notice.cap);
    if (existing) existing.push(notice);
    else byKind.set(notice.cap, [notice]);
  }

  return byKind;
}

/**
 * The notices for one section, or null when none of its caps fired.
 *
 * Null rather than an empty node so a caller can append it unconditionally and get
 * nothing when there is nothing — the same shape the rest of the renderers use.
 */
export function noticesFor(byKind, section) {
  return render((PLACEMENT[section] || []).flatMap((kind) => byKind.get(kind) || []));
}

/**
 * Anything that fired and has no home above.
 *
 * This is the safety net, not the design. A new CapKind added to the domain without a
 * line in PLACEMENT still reaches the screen through here — visible and in the wrong
 * place, which a developer will report, rather than invisible, which nobody can.
 */
export function unplaced(byKind) {
  const rest = [...byKind.entries()]
    .filter(([kind]) => !PLACED.has(kind))
    .flatMap(([, notices]) => notices);

  const node = render(rest);
  if (!node) return null;

  const section = box("section", "notices");
  section.appendChild(el("h2", null, "What was left out"));
  section.appendChild(node);
  return section;
}

function render(notices) {
  if (notices.length === 0) return null;

  const list = box("div", "notices-here");
  for (const notice of notices) {
    list.appendChild(el("p", "notice", notice.detail));
  }

  return list;
}
