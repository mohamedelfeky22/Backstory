# Contract: The Agent Profile

**Date**: 2026-09-09 | **Feature**: [../spec.md](../spec.md) | **Plan**: [../plan.md](../plan.md)

Everything Backstory knows about an agent. It is a way to start a program — not a client, not a
connection, and not a description of a model.

Stored as JSON in `projects.agent_profile_json`, one profile per project, serialised through the
source-generated context like every other document in this codebase.

## Shape

```json
{
  "label": "Claude Code",
  "command": "claude",
  "args": ["-p"],
  "cwd": "{project_root}",
  "stdin": true
}
```

| Field | Type | Required | Rule |
|---|---|---|---|
| `label` | string | yes | What the primary action says: "Fix with Claude Code". 1–40 characters. |
| `command` | string | yes | An executable name resolved against `PATH`, or an absolute path. **Never a shell string** — no pipes, no `&&`, no quoting to unpick. |
| `args` | string[] | no | Passed as an array, in order, exactly as given. At most one placeholder (below). |
| `cwd` | string | no | Defaults to the project root. `{project_root}` is the only substitution. |
| `stdin` | bool | no | Defaults to **true**. False only when `args` carries a placeholder. |

## How the brief is delivered

**Standard input, unless the profile says otherwise.** A command-line argument is readable in the
machine's process list for the life of the run, by anything running as the same user, and the brief is
the densest single document of the developer's private context this product produces. Standard input
also has no length limit, which the argument form does.

| `args` contains | Delivery | Note |
|---|---|---|
| no placeholder | standard input, closed after writing | The default |
| `{brief}` | that argument becomes the brief text | The form `claude -p {brief}` documents |
| `{brief_path}` | that argument becomes the absolute path to `.backstory/briefs/<case-id>.md` | The brief is written there regardless |

**`BACKSTORY_BRIEF` is set on every run**, to that same absolute path, whether or not the profile
mentions it. An agent that would rather open a file than read standard input can do so without
being configured for it, and a wrapper script around one can find the brief without its author
editing the profile.

**The variable carries the path, never the brief.** An environment variable is inherited by every
process the agent goes on to start — a test runner, a package manager, whatever it shells out to —
and the brief is the densest single document of the developer's private context this product
produces. A path is a pointer to a file already sitting in the project the agent is working in.
When no file could be written the variable is not set at all, rather than set to an empty string
an agent would dutifully try to open.

Substitution happens on the **parsed argument array**, never on a command line. A brief containing a
quote, a newline or a semicolon cannot become a second argument or a second command — the same
property that protects `GitCommand` from a hostile filename, and it matters more here, because a
brief contains text a stranger may have written.

**More than one placeholder is a validation error**, not a repeated substitution.

**A `{brief}` argument that would exceed the command-line limit refuses the run** with a reason naming
the budget (FR-010a). It is never truncated: a brief cut at an arbitrary byte still looks like a
brief, and the agent would act on it.

## Validation

Checked when the profile is saved, not when the developer is trying to fix a crash (FR-006):

| Check | Failure |
|---|---|
| `command` non-empty and resolvable to a file | "No program named `x` was found." |
| `cwd` exists and is a directory | "That working directory does not exist." |
| At most one placeholder across `args` | "Use `{brief}` or `{brief_path}` once, not both." |
| `label` present, 1–40 characters | "Give it a name you will recognise." |

A profile that fails is refused with the reason on the same screen. A profile that passed once and
later stops working — the agent was uninstalled — fails at run time instead, states why, and leaves
Copy brief working (FR-006, FR-013).

## Detection and presets

`AgentDetector` looks for known command names on `PATH` and reports which are present. Nothing is
configured automatically; the developer chooses from what was found, or enters their own, or skips.

The starting list is a convenience, not a decision — Build Spec Section 15's third open question
("which agent CLIs ship with built-in presets") is still open, and detection plus a manual option is
what keeps that from blocking the week. Being wrong about an entry costs one configuration step.

| Preset | `command` | `args` | Delivery |
|---|---|---|---|
| Claude Code | `claude` | `["-p"]` | stdin |
| Ollama | `ollama` | `["run", "<model>"]` | stdin |
| Custom | whatever the developer types | as typed | as chosen |

**The Ollama entry is the whole of "local model support".** It starts a program that happens to run a
model locally. Backstory does not speak Ollama's protocol, does not enumerate its models, and cannot
open a connection to it — see the plan's Constitution Check under III.

## What a profile can never contain

No endpoint. No URL. No API key or credential. No model identifier Backstory interprets. No timeout.
No retry count. No second command, no fallback command, no shell.

Each of those is the first field of a provider client, and this is the file where one would look
reasonable. `AgentProcess` runs what it was told to run: no argument is added, reordered or inferred
(FR-005). A runner that helpfully appends `--yes` has become a thing that decides, and deciding
belongs to the agent.
