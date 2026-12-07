# ADR-0001: Record architecture decisions

- **Status:** Accepted
- **Date:** 2026-12-06
- **Related:** [vision.md](../vision.md)

## Context

SGC is being rewritten from a TypeScript prototype into a .NET backend with a React frontend.
It's developed mostly by one person with AI coding agents, and it's public on GitHub. Decisions
made in chat or in someone's head get lost. Agents in particular need a written, stable record
so they don't re-argue settled questions or quietly contradict them.

## Decision

We record significant decisions as Markdown ADRs in `docs/adr/`, numbered sequentially,
following [0000-template.md](0000-template.md).

- An ADR is required for: new modules, new infrastructure dependencies, cross-cutting patterns
  (tenancy, auth, persistence, messaging), public API conventions, and anything expensive to reverse.
- Accepted ADRs are immutable. A change means a new ADR that supersedes the old one.
- Code and agents must follow accepted ADRs. If an implementation needs to deviate, stop and write a `Proposed` ADR first.

## Consequences

**Positive:** the reasoning survives. Agents get authoritative context. It's also strong portfolio material.
**Negative:** a small writing cost per decision.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Decisions in `architecture.md` only | One growing document, so the history of *why* is lost |
| GitHub discussions/issues | Not versioned with the code; agents don't read them by default |
