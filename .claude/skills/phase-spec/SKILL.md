---
name: phase-spec
description: Write the spec for a delivery phase (docs/phases/NN-name.md) from the roadmap in docs/vision.md, in the format defined in docs/phases/README.md. Use when the previous phase is done or the user asks to plan a phase.
argument-hint: <phase number>
disable-model-invocation: true
---

# Write the Phase $ARGUMENTS spec

## Gather

1. Read `docs/vision.md` (§10 Scope, §13 Roadmap, the glossary), `docs/phases/README.md`, and the **previous phase spec, including its Follow-ups**.
2. Read the ADRs this phase implements. If the phase needs a decision no ADR covers, list it as an open question and suggest `/adr`. Don't decide it inside the spec.
3. Check what actually exists in the codebase (modules, endpoints, UI routes) so tasks start from reality, not from assumptions.

## Write `docs/phases/NN-<kebab-name>.md`

Use the structure of `docs/phases/00-foundations.md`:

1. Header: status `Draft`, branch name, ADRs implemented.
2. **Goal and exit demo:** a numbered script a person can run. Each step is observable in the UI or the API.
3. **Scope:** *In* and an explicit *Out* list that names the phase each excluded item belongs to.
4. **Workstreams and tasks:** checkboxes with ids (`A1`, `A2`…). Each task:
   - is PR-sized (≤ ~1 day of work);
   - states its **acceptance criteria**;
   - names the ADRs it follows;
   - includes its tests (happy path, 403, cross-tenant 404, 400) and its FR/HT/EN strings when it has UI.
5. **Definition of done:** the phase-wide quality gates (build, tests, CI, i18n complete, docs updated, demo runs from a clean clone).
6. **Risks and mitigations**, **Open questions**, and an empty **Follow-ups** section.

## Finish

- Add or refresh the phase row in `docs/phases/README.md`.
- Show the user the exit demo and the open questions. Ask them to approve the spec, then set its status to `Ready`.
