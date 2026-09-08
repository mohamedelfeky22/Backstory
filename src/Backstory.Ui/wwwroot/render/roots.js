// "These frames are from somewhere else" — offering the project the trace points at.
//
// A developer pastes a trace whose frames name absolute paths, and none of them resolve,
// because the chosen project is a different checkout. The analysis is correct and useless,
// and the fix is buried: open the chooser, walk down from a drive root, find the folder.
//
// So the paths in the trace are read, a likely root is worked out, and the chooser is
// opened THERE. What this deliberately does not do is switch to it.
//
//   The path comes from pasted text. Pasted text is data, never instruction (Principle
//   VIII), and "index this directory and read its files" is an instruction. Backstory
//   accepts any readable directory as a project root — ProjectDetector validates that it
//   exists and is readable, not that it looks like anyone's code — so a one-click switch
//   would let a trace from a bug report point Backstory at a directory of the pasted
//   text's choosing, to be indexed and rendered on screen, and then carried into a brief.
//
// The developer confirming in the chooser is what turns "the text said so" into "I chose
// it", and they get the detection line of FR-002 while they are there. The cost is one
// click. Re-analysis then happens on its own, so nothing is retyped and the server is
// never restarted.

import { el, box } from "./text.js";

/** Windows drive, UNC, or POSIX absolute. */
const ABSOLUTE = /^([A-Za-z]:[\\/]|[\\/][\\/]|\/)/;

/**
 * The directory the unresolved frames appear to share, or null.
 *
 * Only frames that did not resolve BECAUSE they are not in this project are considered.
 * A frame that carried no file at all, or matched two files, says nothing about where the
 * project is.
 */
export function candidateRoots(result) {
  const directories = (result.frames || [])
    .filter((frame) => frame.unresolved_reason === "not_in_project" && frame.file_ref)
    .map((frame) => String(frame.file_ref))
    .filter((path) => ABSOLUTE.test(path))
    .map(directoryOf);

  if (directories.length === 0) return [];

  const common = commonPrefix(directories);
  if (common.length === 0) return [];

  // The deepest shared directory is usually NOT the root. Two frames in src/A and src/B
  // share "src", and the project is its parent — so the ancestors are offered too, and
  // the developer picks the one that is theirs. Guessing which by looking for a marker
  // would mean asking the server about directories a paste named, before the developer
  // has agreed to any of them.
  const offers = [common];
  let path = common;

  while (offers.length < 4) {
    const parent = parentOf(path);
    if (!parent || parent === path) break;
    offers.push(parent);
    path = parent;
  }

  return offers;
}

/**
 * The offer, or null when there is nothing to offer.
 *
 * Rendered only when nothing resolved. A trace that half-resolves is a developer looking
 * at the right project with some framework frames in it, and suggesting they switch would
 * be wrong as well as loud.
 */
export function renderRootOffer(result, onChoose) {
  if (result.resolved_count > 0) return null;

  const roots = candidateRoots(result);
  if (roots.length === 0) return null;

  const offer = box("section", "root-offer");

  offer.appendChild(el("h2", null, "These frames are from somewhere else"));
  offer.appendChild(el("p", "muted",
    "Nothing in this trace resolved into the project you have chosen. The paths in it "
    + "point here \u2014 open the chooser at whichever of these is your project:"));

  for (const root of roots) {
    const open = document.createElement("button");
    open.type = "button";
    open.className = "root-offer-open";
    open.appendChild(el("span", "root-offer-path", root));
    open.addEventListener("click", () => onChoose(root));
    offer.appendChild(open);
  }

  // Said plainly, because the developer is about to point a program that reads source at
  // a directory a stack trace named.
  offer.appendChild(el("p", "muted",
    "That path came from the text you pasted, so Backstory will not switch to it on its "
    + "own. You will see the folder and what was detected in it before anything is read."));

  return offer;
}

/** The containing directory, or null at a drive or filesystem root. */
function parentOf(path) {
  const cut = Math.max(path.lastIndexOf("\\"), path.lastIndexOf("/"));

  // "D:\\Projects" cuts to "D:", which is a drive rather than a directory to offer.
  if (cut <= 0) return null;

  const parent = path.slice(0, cut);
  return /^[A-Za-z]:$/.test(parent) ? null : parent;
}

function directoryOf(path) {
  const cut = Math.max(path.lastIndexOf("\\"), path.lastIndexOf("/"));
  return cut > 0 ? path.slice(0, cut) : path;
}

/** The deepest directory every path shares, compared a segment at a time. */
function commonPrefix(paths) {
  const split = paths.map((path) => path.split(/[\\/]/));
  const separator = paths[0].includes("\\") ? "\\" : "/";
  const shared = [];

  for (let i = 0; i < split[0].length; i++) {
    const segment = split[0][i];

    // Case-insensitively, because Windows is, and a trace and a disk can disagree on it.
    if (!split.every((parts) => parts[i] !== undefined
      && parts[i].toLowerCase() === segment.toLowerCase())) {
      break;
    }

    shared.push(segment);
  }

  // "D:" alone is a drive, not a directory worth offering.
  return shared.length > 1 ? shared.join(separator) : "";
}
