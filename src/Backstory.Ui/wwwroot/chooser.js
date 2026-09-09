// Choosing a project folder.
//
// This exists because a browser cannot hand a page an absolute filesystem path — a file
// input gives a name and a sandboxed handle, and FR-001 needs a root. So the part of
// Backstory that already has filesystem access does the choosing, and the host bounds
// what it will report: directory names, nothing else.
//
// Two ways in, because they are two different questions. A developer who has been here
// before is switching between projects they already use, and that is FR-004's single
// action — one click on a name, no walk down a folder tree. A developer who is here for
// the first time, or adding a project, browses. The first list is short and at the top;
// browsing is beneath it and always available.

import { el, box } from "./render/text.js";

export function renderChooser(startAt) {
  import("./app.js").then(({ show, api, setProject, showInput, analyse, state, askAboutAgent, shouldAskAboutAgent }) => {
    const page = box("div", "chooser");
    page.appendChild(el("h1", null, "Choose your project folder"));

    const known = box("div", "known-projects");
    const status = el("p", "muted", "");
    const listing = box("div", "chooser-list");

    page.appendChild(known);
    page.appendChild(status);
    page.appendChild(listing);
    show(page);

    loadKnown();
    load(startAt);

    /**
     * The projects this developer already uses (FR-004).
     *
     * Absent rather than empty on a first run, for the same reason the recent-case list
     * is: a heading over nothing is a placeholder, and Section 7.2 does not want one.
     */
    function loadKnown() {
      api("/api/projects")
        .then((result) => {
          const projects = (result.projects || []).filter((p) => p.root !== result.current);

          if (projects.length === 0) return;

          known.appendChild(el("h2", null, "Your projects"));

          for (const project of projects) {
            const row = document.createElement("button");
            row.type = "button";
            row.className = "known-project";

            row.appendChild(el("span", "known-name", project.name));
            row.appendChild(el("span", "known-root", project.root));

            // What was detected, so a developer with two checkouts of the same name can
            // tell them apart without reading the whole path.
            const detail = [
              project.detected_language,
              project.is_git_working_tree === false ? "not a git repository" : null,
            ].filter(Boolean);

            if (detail.length > 0) {
              row.appendChild(el("span", "known-detail", detail.join(" · ")));
            }

            // One click. The folder is already known to be a project, so this goes
            // straight to picking it rather than opening it for browsing.
            row.addEventListener("click", () => pick(project.root));
            known.appendChild(row);
          }
        })
        .catch(() => {
          // A store that cannot be read costs the shortcut and nothing else. The folder
          // tree below still works, which is the part that always works.
        });
    }

    function load(path) {
      const query = path ? "/api/browse?path=" + encodeURIComponent(path) : "/api/browse";

      api(query)
        .then((result) => {
          listing.replaceChildren();

          if (result.path) {
            status.textContent = result.path;

            const choose = document.createElement("button");
            choose.type = "button";
            choose.className = "choose-here";
            choose.textContent = "Use this folder";
            choose.addEventListener("click", () => pick(result.path));
            listing.appendChild(choose);
          } else {
            status.textContent = "";
          }

          if (result.parent) {
            listing.appendChild(row("..", result.parent, false));
          }

          for (const entry of result.entries) {
            listing.appendChild(row(entry.name, entry.path, entry.looks_like_project));
          }

          if (result.truncated) {
            listing.appendChild(el("p", "muted", "That folder has more entries than are shown."));
          }
        })
        .catch((error) => {
          status.textContent = error.message;
        });
    }

    function row(name, path, looksLikeProject) {
      const button = document.createElement("button");
      button.type = "button";
      button.className = "chooser-row" + (looksLikeProject ? " looks-like-project" : "");
      button.appendChild(el("span", "chooser-name", name));

      if (looksLikeProject) {
        button.appendChild(el("span", "chip", "project"));
      }

      button.addEventListener("click", () => load(path));
      return button;
    }

    function pick(path) {
      api("/api/projects", { method: "POST", body: JSON.stringify({ root: path }) })
        .then((project) => {
          setProject(project);

          // FR-002: one line, saying what was detected, before anything else happens.
          const detected = [
            project.detected_language || "no language detected",
            project.build_system || "no build system detected",
            project.is_git_working_tree ? "git working tree" : "not a git repository",
          ].join(" · ");

          // The paste is still in hand, so the developer who switched projects to make it
          // resolve does not have to paste it again. This is the half of "no restart" that
          // is actually felt: choose the right folder and the analysis is simply there.
          if (state.lastText) {
            showInput();
            analyse(state.lastText);
            return;
          }

          // Section 3.1's second question, asked once and skippable. It comes after the
          // folder because the folder is what the product needs; an agent is what it can
          // use. A developer who has answered before goes straight to the paste area.
          if (shouldAskAboutAgent()) {
            askAboutAgent({ firstRun: true });
            return;
          }

          showInput();

          const note = el("p", "detected", detected);
          document.getElementById("screen").prepend(note);
        })
        .catch((error) => {
          // FR-005: say why, on this screen, and let another folder be chosen.
          status.textContent = error.message;
        });
    }
  });
}
