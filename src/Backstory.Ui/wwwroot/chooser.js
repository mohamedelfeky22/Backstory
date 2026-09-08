// Choosing a project folder.
//
// This exists because a browser cannot hand a page an absolute filesystem path — a file
// input gives a name and a sandboxed handle, and FR-001 needs a root. So the part of
// Backstory that already has filesystem access does the choosing, and the host bounds
// what it will report: directory names, nothing else.

import { el, box } from "./render/text.js";

export function renderChooser(startAt) {
  import("./app.js").then(({ show, api, setProject, showInput }) => {
    const page = box("div", "chooser");
    page.appendChild(el("h1", null, "Choose your project folder"));

    const status = el("p", "muted", "");
    const listing = box("div", "chooser-list");

    page.appendChild(status);
    page.appendChild(listing);
    show(page);

    load(startAt);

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
