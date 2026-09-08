# Contract: The Local Interface

**Date**: 2026-09-08 | **Feature**: [../spec.md](../spec.md) | **Plan**: [../plan.md](../plan.md)

The surface the browser talks to. Eight endpoints and a set of rules that apply to all of them.

Everything here is served from `http://127.0.0.1:<port>/`, bound to loopback only. There is no
other origin, no TLS, and no configuration.

---

## Rules that apply to every request

### Who is refused

A request is refused unless **all** of these hold. The reason is never disclosed to the caller
beyond the status code — a probing page learns nothing about which check it failed.

| Check | Rule | Failure |
|---|---|---|
| Method | The method the endpoint declares | `405` |
| Host | `127.0.0.1:<port>` exactly | `403` |
| `Origin` | Absent, or exactly `http://127.0.0.1:<port>` | `403` |
| `Sec-Fetch-Site` | Absent, `same-origin` or `none` | `403` |
| Session token | `X-Backstory-Session` matches this run's token | `403` |

`GET /` and the static assets are exempt from the token check only — the browser cannot send a
token it has not yet been given. Every other check still applies to them.

The token is 256 bits from a cryptographic RNG, generated at startup, held in memory, and never
written to disk or to a log. It reaches the browser once, in the served HTML.

### Headers on every response

```
Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self';
                         img-src 'self' data:; connect-src 'self'; font-src 'self';
                         form-action 'none'; frame-ancestors 'none'; base-uri 'none'
X-Content-Type-Options: nosniff
Referrer-Policy: no-referrer
Cache-Control: no-store
```

`connect-src 'self'` is what makes FR-031 hold inside the browser as well as outside it: a page that
cannot reach another origin cannot leak what it is showing, whatever else goes wrong.

### Errors

Every failure returns a JSON body `{"error": "<sentence>"}` with an appropriate status. A sentence a
developer can act on, never a stack trace, never a raw exception message, and never a path outside
the project.

---

## `GET /`

The interface shell. Serves `index.html` with the session token in a `<meta>` element.

- **200** `text/html; charset=utf-8`
- No token required. Same-origin rules still apply.

## `GET /app.css`, `GET /app.js`, `GET /input.js`, `GET /chooser.js`, `GET /render/*.js`

Static assets, served from embedded resources. Never from disk, so there is nothing beside the
binary to tamper with.

- **200** with the content type for the extension; **404** for anything not embedded.
- No token required. No path traversal is possible: the request path is matched against a fixed set
  of embedded resource names, not joined to a directory.

There is no `/vendor/*` route. This contract carried one while R5 planned to vendor `highlight.js`;
R5 was revised during implementation and the highlighter is written, in `render/highlight.js`, so
there is no third-party asset to serve. The reasoning is recorded in
[research.md](../research.md) under *R5 revised during implementation*. **Every asset the interface
serves is a file somebody has read** — which is what makes `UiAssetTests`'s "no asset references
another origin" worth more than a promise.

## `GET /api/projects`

The projects this developer has used, newest first, and which one is current.

```json
{
  "current": "D:\\Projects\\Shop",
  "projects": [
    { "root": "D:\\Projects\\Shop", "name": "Shop", "detected_language": "csharp",
      "build_system": "dotnet", "is_git_working_tree": true, "last_used_at": "2026-09-08T11:02:14Z" }
  ]
}
```

## `POST /api/projects`

Choose a project. Body `{"root": "<absolute path>"}`.

- **200** with the same shape as one entry above, on success — this is FR-002's one-line confirmation
  in structured form.
- **400** when the path is not a usable project root, with the reason (FR-005).

## `GET /api/browse?path=<absolute path>`

The folder chooser (FR-001). Lists directories only — never file contents.

```json
{
  "path": "D:\\Projects",
  "parent": "D:\\",
  "entries": [ { "name": "Shop", "path": "D:\\Projects\\Shop", "looks_like_project": true } ]
}
```

`looks_like_project` is a hint for the chooser — a marker directory such as `.git` or a project file
is present. It is a convenience, not a filter: any directory can be chosen.

An omitted `path` lists the roots available on this machine.

**This endpoint reads directory names from anywhere on the machine, and that is the point** — a
developer's project can be anywhere. It is why the request guard above exists, and why it lists
names only: no sizes, no contents, no hidden entries, and nothing that reads a file.

## `POST /api/analyze`

The centre of the feature. Body `{"text": "<captured output>"}`.

Runs `AnalysisPipeline.Run` against the current project with the clock read once, here, at the edge.

- **200** with the analysis document exactly as defined by
  [`contracts/analysis-output.schema.json`](../../001-stack-trace-resolution/contracts/analysis-output.schema.json),
  `schema_version: 2`. **Not a browser-shaped variant of it** — the same bytes `backstory --json`
  would print.
- **400** when the body carries no text.
- **413** when the text exceeds the input cap. The cap already exists and already reports itself as
  a notice; this status is for the case where nothing could be parsed at all.

## `GET /api/cases?limit=<n>`

Recent cases for the current project, newest first, default 10, maximum 50.

```json
{
  "cases": [
    { "id": 42, "error_type": "System.NullReferenceException", "kind": "exception",
      "created_at": "2026-09-08T10:14:02Z", "status": "analysed",
      "occurrence_count": 3 }
  ]
}
```

Absent rather than empty when the project has no cases — FR-025 forbids an empty-state card, and the
absence starts here.

## `GET /api/cases/{id}`

Re-analyses a stored case's captured input against the project as it is now, and returns the
analysis document.

Re-analysed rather than replayed, deliberately: the code has moved on since, and rendering week-old
evidence as current would be a claim the product cannot support. The spec records this as a
load-bearing assumption.

- **200** the analysis document, as `POST /api/analyze`.
- **404** when no such case belongs to the current project. A case from another project is a `404`,
  not a `403` — the caller learns nothing about what exists elsewhere.

## `POST /api/brief`

Composes the Week 2 brief for an analysis and returns it as text, for the pinned Copy brief action.

Body `{"case_id": 42}` or `{"text": "<captured output>"}`.

```json
{ "markdown": "# Backstory brief\n…", "estimated_tokens": 2606, "within_budget": true,
  "redaction_count": 1, "omitted": ["recent commit history"] }
```

## `POST /api/heartbeat`

The interface calls this while it is open. When no heartbeat has arrived for the grace period, the
host exits.

This is the whole of Principle IV's compliance: Backstory runs while the developer is looking at it
and not otherwise. It is not an optimisation and should not be removed as one.

- **204** always.

---

## What is deliberately absent

No endpoint writes to the project. No endpoint reads a file's contents outside what the analysis
already reads. No endpoint starts a process. No endpoint takes a path that is joined to a served
directory. No endpoint accepts a callback URL, a webhook, or anything that would make Backstory
originate a request.

There is no settings endpoint, no agent configuration, and no case-marking. Those are Week 4, and
Principle IX says they do not get a placeholder now.
