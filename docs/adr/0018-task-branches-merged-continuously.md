# ADR-0018: One short-lived branch and pull request per task, merged into main continuously

- **Status:** Accepted
- **Date:** 2026-12-06
- **Deciders:** Project owner
- **Related:** [ADR-0003](0003-monorepo-and-rewrite-strategy.md) (amended: rewrite procedure), [Phase 0](../phases/00-foundations.md)

## Context

- ADR-0003's procedure ran all of Phase 0 on one branch, `v2/foundations`, and merged it into `main` only when Phase 0's definition of done was met.
- After workstreams A and B, that branch already held 15 commits and 155 changed files. One end-of-phase pull request would be too large to review well.
- The project owner merged that branch into `main` on 2026-12-06 (pull request #2), before the end of Phase 0, and chose to merge each task as it's done from now on.
- Nothing is in production. The README states that the rewrite is in progress.
- `CLAUDE.md` already asks for short-lived branches per task (`feat/p0-…`).

## Decision

**Each task gets its own short-lived branch from `main` and its own pull request, merged as soon as the task is done.** No long-lived phase branch.

- **Branch names:** `feat/p<phase>-<task>-<slug>` for phase tasks (`feat/p0-c1-ids-and-time`), `docs/<slug>` for docs-only changes, `fix/<slug>` for fixes.
  A small group of tightly linked tasks may share a branch (B2–B4 did).
- **Pull requests:** pushing a branch goes with opening a pull request into `main`.
  The description says what changed, how it was tested, which dependencies were added (`CLAUDE.md`, rule 7) and which Haitian Creole strings need review.
- **Merging:** the project owner merges once the task's gates pass (build, tests, format and lint; later the CI checks from task I5). The branch is deleted after the merge.
- **Unfinished phases on `main`:** `main` may contain a phase that isn't complete. During Phase 0 the web app doesn't build until task G1. That's accepted and stated in the README.

## Consequences

### Positive

- Small pull requests that can be reviewed properly, and a `main` that shows real progress.
- Each pull request is a natural checkpoint for the review subagents and, from task I5, for CI.

### Negative / costs

- `main` can be partly broken while a phase is in progress (the web app until G1). Anyone cloning `main` must read the README status.
- More pull requests to open and merge. That's cheap with `gh pr create`.

### Follow-ups

- [x] ADR-0003 status line: amended by this ADR.
- [x] `CLAUDE.md` (Git) and the Phase 0 spec header describe this flow.
- [x] Owner: delete the merged `v2/foundations` branch on GitHub.
- [ ] Once CI exists (task I5): protect `main` so that pull requests need passing checks.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keep one branch per phase and merge at the end (ADR-0003 as written) | Very large pull requests that are hard to review, and `main` shows nothing until the phase ends |
| Commit straight to `main`, without pull requests | No review checkpoint, and nowhere for CI checks to gate a change once they exist |
