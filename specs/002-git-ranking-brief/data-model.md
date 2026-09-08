# Phase 1 Data Model: Git Evidence, Suspect Ranking, and the Brief

**Date**: 2026-09-08 | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Everything in `Backstory.Domain` is an immutable record, as in Week 1. Wire names are `snake_case`
and are contract; C# members are `PascalCase`.

## Where the new entities sit

```text
AnalysisResult (Week 1, extended)
├── Frames, Windows, Redaction, Notices        unchanged
├── GitEvidence?          per implicated file, absent with a reason
├── Suspects[]            ranked, each carrying the signals that fired
├── PriorOccurrence?      from the case store
└── Brief?                generated on request
```

---

## GitAvailability

Why Git evidence is present or absent. Absence is always explained (FR-006, FR-007).

| Value (wire) | Meaning |
|---|---|
| `available` | Queries ran and answered |
| `not_a_repository` | The project root is not a work tree |
| `git_not_found` | The `git` binary could not be started |
| `query_failed` | Git ran and returned an error |
| `timed_out` | The Git stage exceeded its budget |

**Validation**: `available` requires evidence to be present; every other value requires a
human-readable reason to accompany it. There is no state meaning "no evidence and no explanation".

---

## LineAttribution

Who last changed the failing line (FR-002).

| Field | Type | Notes |
|---|---|---|
| `commit` | string | Short identifier |
| `author` | string | Name as recorded; redacted before display like any captured text |
| `authored_at` | timestamp | ISO 8601, UTC |
| `summary` | string | Commit subject, capped |
| `is_uncommitted` | bool | Git attributes uncommitted lines to the all-zero commit; surfaced as a fact rather than shown as a hash of zeroes |

**Validation**: absent for an untracked file, a repository with no commits, or a shallow clone where
history does not reach. Each of those is a reason, not a failure.

---

## CommitSummary

One commit touching an implicated file inside the recency window (FR-003).

| Field | Type | Notes |
|---|---|---|
| `commit` | string | Short identifier |
| `author` | string | Redacted before display |
| `authored_at` | timestamp | ISO 8601, UTC |
| `subject` | string | Capped per FR-030 |

**Validation**: ordered newest first. The list is capped; when the cap fires a notice is emitted, as
with every other cap in the system.

---

## WorkingChange

Uncommitted changes to an implicated file (FR-004, FR-005).

| Field | Type | Notes |
|---|---|---|
| `has_changes` | bool | Working tree or index differs from HEAD |
| `touches_failing_line` | bool | **The highest-weight signal in the system** |
| `diff` | string | Unified diff, redacted and capped |
| `diff_truncated` | bool | Set when the cap fired |

**Validation**: `touches_failing_line` implies `has_changes`. Staged changes count: a developer who
ran `git add` still has uncommitted work, and reporting otherwise would be wrong exactly when they
are mid-fix.

---

## GitEvidence

Everything Git knows about one implicated file.

| Field | Type | Notes |
|---|---|---|
| `path` | absolute path | The file this concerns |
| `availability` | GitAvailability | |
| `reason` | string or null | Required unless `available` |
| `attribution` | LineAttribution or null | |
| `recent_commits` | list of CommitSummary | |
| `working_change` | WorkingChange or null | |

---

## SignalKind

The fixed set from Build Spec Section 5.1. **Closed by design**: FR-013 forbids scoring from anything
outside it, so adding a member is a specification change, not an implementation detail.

| Value (wire) | Weight | Band |
|---|---|---|
| `failing_line_in_working_diff` | 100 | Very high |
| `solved_before_in_project` | 100 | Very high |
| `resolves_into_project` | 50 | High |
| `file_has_uncommitted_changes` | 50 | High |
| `committed_within_24h` | 25 | Medium |
| `dependency_changed_since_commit` | 25 | Medium |

---

## Signal

One reason a suspect scored. The unit of explanation.

| Field | Type | Notes |
|---|---|---|
| `kind` | SignalKind | |
| `weight` | int | Denormalised so the rendered output can be checked against the total by eye |
| `detail` | string | The human sentence: "you edited this line 6 minutes ago and haven't committed it" |

**Validation**: `weight` must equal the kind's weight. A signal whose weight disagrees with its kind
is a programmer error, not bad input.

---

## Suspect

A resolved frame with its score and its reasons (FR-010 to FR-014).

| Field | Type | Notes |
|---|---|---|
| `frame_ordinal` | int | Ties back to the Week 1 frame |
| `path` | absolute path | |
| `line` | int | |
| `symbol` | string | |
| `signals` | list of Signal | May be empty |
| `score` | int | |
| `rank` | int | 1-based |

**Validation — the invariant that carries Principle VII**: `score` equals the sum of `signals`
weights. Exactly. A score that exceeds its stated reasons is a confidence value in disguise, which
FR-013 forbids and which the whole ranking design exists to avoid. Every resolved frame produces a
suspect, including one with no signals (FR-014); ranking is by score descending, then frame ordinal
ascending.

---

## ErrorSignature

A stable identity for "this kind of error" (FR-015).

| Field | Type | Notes |
|---|---|---|
| `value` | string | Hex digest |
| `normalised` | string | The normalised text that was hashed — kept so a developer can see *why* two errors were considered the same |

**Validation**: depends only on error type and message. Two errors differing only in variable detail
hash equally; two genuinely different errors do not. Retaining `normalised` is a Principle VII
requirement rather than a debugging convenience: a recall claim the developer cannot check is a
claim they must simply trust.

---

## PriorOccurrence

What the store remembers about this signature in this project (FR-017).

| Field | Type | Notes |
|---|---|---|
| `case_id` | string | |
| `first_seen_at` | timestamp | |
| `last_seen_at` | timestamp | |
| `occurrence_count` | int | |
| `status` | enum | `new` \| `analysed` \| `sent` \| `solved` \| `discarded` |
| `resolution` | string or null | Null until Week 4; agent runs supply the content |

**Validation**: scoped to the project (FR-019). A signature seen in another project must not surface
here — a recall from someone else's codebase is worse than no recall.

---

## Brief

The document handed to an agent (FR-022 to FR-033).

| Field | Type | Notes |
|---|---|---|
| `markdown` | string | The document itself |
| `estimated_tokens` | int | Per R7; always described as an estimate |
| `budget` | int | Default 3,000 |
| `within_budget` | bool | |
| `reductions` | list of Reduction | What was dropped to fit |
| `redaction_count` | int | Carried into the brief, not just the screen |
| `path` | absolute path or null | Where it was written |

### Reduction

| Field | Type | Notes |
|---|---|---|
| `what` | enum | `source_windows` \| `recent_commits` \| `working_diff` \| `low_ranked_suspects` \| `raw_input` |
| `detail` | string | Stated in the brief itself, not only in the log |

**Validation**: `within_budget` false with an empty `reductions` list means reduction ran out of
things to drop and the brief still does not fit — a real outcome that must be reported rather than
hidden.

---

## Store schema

The Section 10 model, in one SQLite file. Full DDL in
[`contracts/store-schema.sql`](./contracts/store-schema.sql).

```text
projects (id, root_path UNIQUE, name, detected_language, build_system, git_remote, created_at)
cases    (id, project_id, signature, kind, error_type, error_message, raw_input,
          status, created_at, solved_at)
frames   (id, case_id, ordinal, raw, symbol, file, line, is_user_code, resolved_path)
evidence (id, case_id, kind, payload_json)     -- code_window | git_blame | git_commits
                                               -- working_diff | suspects
runs     (id, case_id, agent_label, brief_text, token_estimate, redaction_count,
          started_at, ended_at, exit_code, output_text, diff_text, explanation_text)
```

**Validation**: `cases.signature` is indexed with `project_id` because that pair is the only lookup
the feature performs. `runs` is written this week with the agent columns null; Week 4 fills them,
which is why they exist now rather than being added later.

**Forward compatibility**: the schema is Section 10's as written, including columns Week 2 does not
populate. Creating the table Week 4 needs is nearly free now and avoids a migration on a store that
by then contains a developer's history.
