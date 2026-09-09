# Specification Quality Checklist: The Agent Loop

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-09-09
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

Four things needed a second pass, and two of them are questions for the reader rather than fixes.

**The request as posed did not fit the constitution, and was narrowed rather than refused.** It asked
for LLM integration, local provider support such as Ollama, and automated patch generation. Two of
those three are prohibited as worded: Principle I bans inference inside Backstory and Principle III
bans the request that would carry it, including to a service on this machine; Principle II gives
patch authorship to the agent exclusively and Principle VI bans Backstory writing to source. What
survives is what Week 4 was always meant to be — a local agent run as a subprocess, its work
rendered. Ollama is reachable as an agent profile (`ollama run <model>`) because that is a command,
not a client. Both narrowings are recorded as load-bearing assumptions so that anyone who meant the
wider thing can see exactly what to amend.

**The CLI wrapper needs a constitutional reading, and this specification takes one.** Principle VI
permits read-only Git queries and the agent subprocess; `bst dotnet test` is neither, and Build Spec
Section 4.2 requires it. The assumption stated is that the prohibition is on Backstory executing
project commands *of its own accord*, and FR-044 turns that reading into a testable requirement — one
command, the developer's own argument vector, never chosen or retried. **This is the single item most
worth challenging before implementation.** If the reading is rejected, US6 and Section 4.2 go with
it, and the rest of the week is unaffected.

**Build Spec Section 15's third open question is still open.** "Which agent CLIs ship with built-in
presets at launch" was never resolved, and the constitution's statement that every Section 15
question is answered does not cover it — it addresses the other four. Rather than block on it, FR-002
requires detection of what is present on the machine plus a manual option, which makes the preset
list a convenience. The cost of a wrong list is one configuration step. Worth resolving deliberately
when the constitution is next amended.

**An implementation detail was removed on the second pass.** SC-014 originally read "verifiable by
comparing every change on disk against what the agent was permitted to do", which describes a method
rather than an outcome. It now states the property — no file in the project is modified by Backstory
itself — and how it is checked belongs to the plan.

Three assumptions are marked load-bearing and are the ones to challenge before implementation: that
there is no provider client of any kind, that Backstory observes the agent's diff rather than
authoring one, and the wrapper's reading of Principle VI above.
