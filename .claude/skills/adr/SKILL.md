---
name: adr
description: Draft a new Architecture Decision Record in docs/adr/ from the project template, with the next number. Use when a decision affects module boundaries, adds an infrastructure dependency or a non-trivial library, changes a cross-cutting pattern (tenancy, auth, persistence, messaging, API conventions), or when an implementation would deviate from an accepted ADR.
argument-hint: <decision title>
---

# Draft an ADR

Decision to record: **$ARGUMENTS**

## Steps

1. **Number:** list `docs/adr/` and take the next free four-digit number. File name: `NNNN-<kebab-case-title>.md`.
2. **Context:** read `docs/adr/0000-template.md`, `docs/adr/README.md`, every ADR related to the topic, and the relevant parts of `docs/vision.md`.
   If the decision touches existing code, read that code too.
3. **Drivers:** if the forces behind the decision (constraints, requirements, what hurts today) aren't clear from the conversation and the docs, **ask the user**. Don't invent them.
4. **Write the ADR:**
   - `Status: Proposed`, today's date, and links to related ADRs and phase specs.
   - **Context:** factual and specific to SGC (on-prem parity, multi-tenancy, solo team, licensing).
   - **Decision:** one sentence, then the implementation-relevant details.
   - **Consequences:** positive *and* negative. Add follow-ups if any.
   - **Alternatives:** at least two genuine options, each with the concrete reason it lost.
     For any library, include its license and whether it complies with ADR-0015.
5. **Index:** add a row to the table in `docs/adr/README.md`.
6. **Supersession:** if this replaces an accepted ADR, say so in the new ADR. **Don't edit the old ADR** until the user accepts the new one; then change only its status line to `Superseded by ADR-NNNN`.
7. **Report:** give a short summary of the decision and the main trade-off, then ask the user whether to mark it `Accepted`.
