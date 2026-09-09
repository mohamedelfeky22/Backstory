# Contract: The Run Surface

**Date**: 2026-09-09 | **Feature**: [../spec.md](../spec.md) | **Plan**: [../plan.md](../plan.md)

What the interface adds to talk about agents and runs. Eight endpoints, on the same host, under the
same rules as [feature 003's contract](../../003-analysis-view/contracts/ui-api.md).

**Every rule there still applies**: loopback only, the session token in `X-Backstory-Session`, the
`Origin` and `Sec-Fetch-Site` checks, the Content-Security-Policy, `{"error": "<sentence>"}` on
failure, and no reason disclosed beyond the status code. Nothing below relaxes any of them — including
the polling endpoint, which is why live output is polled rather than pushed (see
[research.md](../research.md) R4).

---

## `GET /api/agent`

The configured agent for the current project, and what was found on this machine.

```json
{
  "configured": { "label": "Claude Code", "command": "claude", "args": ["-p"],
                  "cwd": "D:\\Projects\\Shop", "stdin": true },
  "detected": [ { "label": "Claude Code", "command": "claude" },
                { "label": "Ollama", "command": "ollama" } ]
}
```

`configured` is `null` when none is set — which is not an error state. It is the state AC-11 requires
to be fully usable, and the interface answers it by making the primary action Copy brief.

## `POST /api/agent`

Set the profile. Body is the profile of
[agent-profile.md](./agent-profile.md).

- **200** with the stored profile.
- **400** with the validation failure, in the words that contract fixes (FR-006).

## `DELETE /api/agent`

Remove it. **204**. The product returns to the no-agent state, which is a supported way to work rather
than a degraded one.

## `POST /api/run`

Start a run. Body `{"case_id": 42}`.

Composes the brief, writes it to `.backstory/briefs/<case-id>.md`, records the run as started, and
starts the process. The clock is read once here, at the edge, and passed inward.

```json
{ "run_id": 7, "agent_label": "Claude Code", "started_at": "2026-09-09T10:14:02Z",
  "estimated_tokens": 2606, "within_budget": true, "redaction_count": 1 }
```

| Status | When |
|---|---|
| **200** | Started |
| **400** | No case, or no agent configured — the caller should not have offered the action |
| **409** | A run is already live for this case (FR-021). The body names the live run. |
| **422** | The brief will not fit the profile's `{brief}` argument (FR-010a). The body names the budget. |
| **502** | The command could not be started. The run is recorded as `failed_to_start`. |

**Nothing is sent before this call.** The preview the developer reads first comes from
`POST /api/brief`, which composes without starting anything — that separation is what makes FR-007
checkable rather than a matter of front-end discipline.

## `GET /api/run/{id}?from=<offset>`

The poll. Returns the run's state and everything appended since `from`. This is also the heartbeat, so
a browser watching a run keeps the host alive by watching it, and a closed tab stops both.

```json
{ "run_id": 7, "state": "running", "outcome": null, "exit_code": null,
  "from": 4096, "next": 8192, "dropped_bytes": 0,
  "output": "…the bytes between from and next…" }
```

| Field | Meaning |
|---|---|
| `state` | `starting`, `running`, or `ended` |
| `outcome` | `null` while running; then `completed`, `failed`, `stopped`, `failed_to_start` |
| `next` | The offset to pass on the next poll |
| `dropped_bytes` | How much fell out of the 2 MB buffer before `from` — never a silent resync |

- **200** always while the run exists.
- **404** for a run belonging to another project.

`dropped_bytes > 0` is what the interface renders as a notice where the missing output was, in the
place the content would have been — the rule feature 003 established for every other absence.

## `POST /api/run/{id}/stop`

Kill the process and its tree. **204**, returned after the tree is gone rather than after the signal
is sent, so the one-second bound of AC-10 is measurable from the caller's side.

## `GET /api/run/{id}/solution`

The result, once the run has ended. Shape and constraints in
[solution.schema.json](./solution.schema.json), evaluated by `JsonContractTests` exactly as the
analysis document is.

The diff in it is read from the working tree, not composed (R6), and the explanation is extracted, not
written (R7). Both are captured text and both render through `render/text.js`.

- **200** with the solution.
- **409** while the run is still going.

## `GET /api/run/{id}/sent`

Exactly what left the machine, read back from the run record.

```json
{ "run_id": 7, "agent_label": "Claude Code", "sent_at": "2026-09-09T10:14:02Z",
  "estimated_tokens": 2606, "redaction_count": 1, "markdown": "# Backstory brief\n…" }
```

This is the click-through half of Principle VII — *"the privacy state MUST be visible at all times,
with a click-through record of exactly what was sent once a brief leaves the machine."* The indicator
in the header is the visible half; without this the principle was satisfied in the database, where
`runs.brief_text` had been faithfully recorded since Week 2, and not in the product, where nothing
could reach it.

**Read from the store, not from the session**, so it survives the run ending, the window closing and
the host restarting — which is what FR-011's "for the life of the case" means. And **not recomposed**:
a screen that rebuilt the brief could differ from what actually went, which is the one thing this
record must never do.

- **200** with the recorded bytes.
- **404** when no such run belongs to the current project.

## `POST /api/run/{id}/follow-up`

Body `{"note": "<the developer's words>"}`. Composes a new brief carrying the note **inside the
untrusted-content boundary** (FR-048), and starts a **new run** in the same working directory.

Returns the same body as `POST /api/run`, with the new `run_id`. The previous run is untouched: its
record of what was sent and what came back stays exactly as it was, which is what FR-011 and
Principle VII need it for.

## `POST /api/cases/{id}/solved`

Mark the case solved (FR-036). **200** with the case's new status. Marking a solved case solved again
is not an error.

---

## What is deliberately absent

**No discard endpoint.** Discard closes the result and nothing else, so it is a front-end action with
nothing to persist. The spec records this as an assumption rather than a decision, and if it grows to
mean "mark the case discarded" it gains an endpoint then.

**No endpoint that sends anything on its own.** Every send is a `POST /api/run` or a follow-up, both
of which need a developer's action to reach.

**No endpoint that writes to the project.** The agent writes; Backstory reads the result.

**No provider, model, key or endpoint field anywhere in this surface.** Stated in three contracts now
because it is the kind of field that arrives looking helpful.
