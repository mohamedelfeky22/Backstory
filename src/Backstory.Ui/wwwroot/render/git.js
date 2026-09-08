// What Git knows, with the uncommitted diff given the room it deserves.
//
// Build Spec 7.3: "The uncommitted diff is often the entire answer and should be
// visually prominent when it exists." That sentence is the reason this section is
// ordered the way it is — attribution first, because "you changed this line and have
// not committed it" is the moment Section 3.3 calls the demo; then the diff; then the
// commit list, which is context rather than cause.

import { el, box, withRedactionChips } from "./text.js";
import { renderDiff } from "./diff.js";
import { noticesFor } from "./notices.js";

export function renderGit(result, caps) {
  const bounded = noticesFor(caps, "git");

  if (result.git_evidence.length === 0) {
    // Not "no section". A stage that ran out of time before reaching any file has
    // something to say, and saying nothing would read as "nothing changed".
    if (!bounded) return null;

    const only = box("section", "git");
    only.appendChild(el("h2", null, "What changed recently"));
    only.appendChild(bounded);
    return only;
  }

  const section = box("section", "git");
  section.appendChild(el("h2", null, "What changed recently"));

  for (const evidence of result.git_evidence) {
    const item = box("article", "git-file");
    item.appendChild(el("h3", "git-path", evidence.path));

    // FR-021: an absence states its reason where the evidence would have been. Not an
    // empty section — a developer who cannot tell "nothing changed" from "we could not
    // look" has been told nothing.
    if (evidence.availability !== "available") {
      item.appendChild(el("p", "muted", "No git evidence: " + (evidence.reason || "unknown reason") + "."));
      section.appendChild(item);
      continue;
    }

    if (evidence.attribution) {
      item.appendChild(attribution(evidence.attribution));
    }

    const change = evidence.working_change;

    if (change && change.has_changes) {
      const heading = el("p", change.touches_failing_line ? "git-diff-headline" : "muted",
        change.touches_failing_line
          ? "Uncommitted changes touch the failing line."
          : "Uncommitted changes in this file, away from the failing line.");

      item.appendChild(heading);
      item.appendChild(renderDiff(change.diff));

      if (change.diff_truncated) {
        item.appendChild(el("p", "muted", "The diff was too large to show in full."));
      }
    }

    if (evidence.recent_commits.length > 0) {
      const list = box("ul", "commits");

      for (const commit of evidence.recent_commits) {
        const row = box("li", "commit");
        row.appendChild(el("span", "commit-hash", commit.commit));
        row.appendChild(el("span", "commit-date", (commit.authored_at || "").slice(0, 10)));
        row.appendChild(withRedactionChips(commit.subject, "commit-subject"));
        row.appendChild(withRedactionChips(commit.author, "commit-author"));
        list.appendChild(row);
      }

      item.appendChild(list);
    }

    section.appendChild(item);
  }

  if (bounded) section.appendChild(bounded);

  return section;
}

function attribution(a) {
  if (a.is_uncommitted) {
    return el("p", "git-uncommitted", "This line is not committed. It is your working copy.");
  }

  const line = box("p", "git-attribution");
  line.appendChild(document.createTextNode("Last changed by "));
  line.appendChild(withRedactionChips(a.author, "commit-author"));

  // authored_at is null exactly when the line is uncommitted, which the branch above
  // already handled — so its absence here means Git named a commit without a time.
  line.appendChild(document.createTextNode(
    a.authored_at ? " on " + a.authored_at.slice(0, 10) + " (" + a.commit + ")" : " (" + a.commit + ")"));

  if (a.summary) {
    line.appendChild(el("span", "commit-subject", " — " + a.summary));
  }

  return line;
}
