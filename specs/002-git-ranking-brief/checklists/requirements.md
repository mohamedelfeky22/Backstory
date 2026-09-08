# Specification Quality Checklist: Git Evidence, Suspect Ranking, and the Brief

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-09-08
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain
- [x] Requirements are testable and unambiguous
- [x] Success criteria are measurable
- [x] Success criteria are technology-agnostic (no implementation details)
- [x] All acceptance scenarios are defined
- [x] Edge cases are identified
- [x] Scope is clearly bounded
- [x] Dependencies and assumptions identified

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria
- [x] User scenarios cover primary flows
- [x] Feature meets measurable outcomes defined in Success Criteria
- [x] No implementation details leak into specification

## Notes

- Items marked incomplete require spec updates before `/speckit-clarify` or `/speckit-plan`

### Validation record — 2026-09-08, iteration 1

All items pass. Four judgement calls are recorded so a reviewer can challenge them here rather
than discover them during implementation.

1. **"Git" and "SQLite" appear in the spec, and are not treated as implementation details.**
   Git is the subject matter — the evidence being gathered is Git's, and no other tool has it.
   SQLite is named only in the Input line quoting the user's description and in the assumption
   that resolves where the store lives; the requirements themselves say "a single file the user
   can inspect with standard tools", which is the property that matters and is testable without
   naming a database. Token estimation, likewise, is specified as a reported estimate within a
   budget rather than as a method.

2. **Zero clarification markers, four documented assumptions instead.** Two are marked
   load-bearing because a reviewer disagreeing with them would change real work: where the case
   store lives, and what "prior resolution" can mean before any agent has run. Both are resolved
   from the Build Spec's own text rather than invented — the store question is settled by the
   `projects` table carrying a `root_path`, which only makes sense across projects — so recording
   the reasoning and proceeding is better than blocking. They are the first thing to check if the
   plan feels wrong.

3. **The clock is declared an input rather than banned.** Two Section 5.1 signals are
   time-relative, so the analysis cannot be a pure function of project and trace alone, and
   FR-035 states determinism in terms of inputs including the clock reading. This is a real
   tension with Principle I, resolved rather than glossed: the same trace, project and instant
   must still produce byte-identical output, which SC-013 tests.

4. **Requirement numbering restarts at FR-001.** These are feature 002's requirements and are
   unrelated to the identically numbered requirements of feature 001. The Requirements section
   says so explicitly, because two open specs with an FR-005 apiece is exactly the kind of thing
   that goes wrong quietly.
