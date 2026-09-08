// Screen 1: the paste area, and the cases you looked at recently.
//
// Section 7.2 is emphatic about what is not here: no dashboard, no stats, no
// empty-state cards. A developer opens this with something already in their clipboard.

import { el, box } from "./render/text.js";

/**
 * What a dragged file may be.
 *
 * A stack trace is text and is small. The drop target accepts anything the operating
 * system will hand it, which includes a screenshot, a core dump and a 40 GB VM image —
 * and `file.text()` on any of those reads the whole thing into the tab before the host
 * ever sees it. The host already caps what it will read; this is the same bound one step
 * earlier, where the file actually is.
 *
 * The size is generous next to any real trace and small next to anything that would
 * hurt. The type test is deliberately loose: browsers report an empty type for plenty of
 * ordinary text files, so an unknown type is allowed through and only a positively
 * non-text one is refused.
 */
const MAX_DROPPED_BYTES = 8 * 1024 * 1024;

function looksLikeText(file) {
  if (!file.type) return true;
  return file.type.startsWith("text/")
    || file.type === "application/json"
    || file.type === "application/xml";
}

export function renderInput() {
  // Imported lazily to avoid a cycle: app.js owns the screen and calls in here.
  import("./app.js").then(({ show, analyse, openCase, api, state }) => {
    const page = box("div", "input-screen");

    const area = document.createElement("textarea");
    area.className = "paste";
    area.placeholder = "Paste your error, stack trace, or test output.";
    area.setAttribute("aria-label", "Paste your error");

    // FR-007: analysis begins on paste. No submit button, because the developer has
    // already told us what they want by pasting.
    area.addEventListener("paste", (event) => {
      const text = (event.clipboardData || window.clipboardData).getData("text");
      if (text && text.trim()) {
        event.preventDefault();
        analyse(text);
      }
    });

    // FR-008: a dragged file is the same intent by another route.
    area.addEventListener("dragover", (event) => event.preventDefault());
    area.addEventListener("drop", (event) => {
      event.preventDefault();
      const file = event.dataTransfer.files[0];
      if (!file) return;

      // Refused on the same screen, in a sentence, with the paste area still there to
      // use. FR-035 rules out a dialog and there is nothing here worth one.
      if (!looksLikeText(file)) {
        area.placeholder = "That is not a text file. Paste the error instead.";
        return;
      }

      if (file.size > MAX_DROPPED_BYTES) {
        area.placeholder = "That file is too large to read. Paste the error instead.";
        return;
      }

      file.text().then((text) => {
        if (text && text.trim()) analyse(text);
      });
    });

    page.appendChild(area);
    show(page);

    // Focused on arrival, so a paste is the first thing that can happen (FR-006).
    area.focus();

    api("/api/cases?limit=8")
      .then((recent) => {
        // FR-025: absent rather than an empty-state card.
        if (!recent.cases || recent.cases.length === 0) return;

        const list = box("section", "recent");
        list.appendChild(el("h2", null, "Recent cases"));

        for (const item of recent.cases) {
          const row = document.createElement("button");
          row.type = "button";
          row.className = "recent-case";

          row.appendChild(el("span", "recent-type", item.error_type || item.kind));
          row.appendChild(el("span", "recent-when", (item.created_at || "").slice(0, 10)));

          if (item.status === "solved") {
            row.appendChild(el("span", "chip chip-solved", "solved"));
          }

          if (item.occurrence_count > 1) {
            row.appendChild(el("span", "recent-count", "×" + item.occurrence_count));
          }

          row.addEventListener("click", () => openCase(item.id));
          list.appendChild(row);
        }

        page.appendChild(list);
      })
      .catch(() => {
        // A store that cannot be read costs the list and nothing else. The paste area
        // above it still works, which is the part the developer came for.
      });
  });
}
