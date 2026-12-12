# ADR-0003: Monorepo layout and rewrite strategy

- **Status:** Accepted, amended by [ADR-0017](0017-dotnet-sdk-pin-and-tools-at-repository-root.md) (`global.json` and the tool manifest move to the root),
  [ADR-0018](0018-task-branches-merged-continuously.md) (one branch and pull request per task instead of one branch per phase)
  and [ADR-0029](0029-solution-file-at-the-repository-root.md) (`Sgc.slnx` moves to the root)
- **Date:** 2026-12-06
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md), [ADR-0012](0012-frontend-react-spa.md), [Phase 0](../phases/00-foundations.md)

## Context

- The existing repo (`andyrub18/sgc`, public) holds a TanStack Start prototype: login, layout,
  product tour, FR/HT/EN i18n, an SOP list. It has about 9 commits and isn't used in production.
- The backend moves to .NET. The React UI (components, translations, tour) is worth keeping.
- Options: a new repository, a separate folder sharing the same Git repo (a worktree), or restructuring in place.

## Decision

**Rewrite in place, in the same repository, as a monorepo.**

```text
/
├── CLAUDE.md            # agent instructions (root)
├── .claude/             # agent settings, rules, skills, subagents
├── docs/                # vision, ADRs, phase specs, archive
├── backend/             # .NET solution (Sgc.slnx), global.json, Directory.*.props
├── web/                 # React SPA (moved from the repo root)
├── deploy/              # Keycloak realm exports, docker-compose (on-prem), Helm (later)
└── .github/workflows/   # CI
```

Procedure:

1. Commit or park the prototype's work in progress on its branch. Then **tag the last prototype commit `prototype-ts`** so it stays easy to find.
2. Do Phase 0 on a branch (e.g. `v2/foundations`): `git mv` the React app into `web/`, strip the
   TanStack Start server parts, and add `backend/`. Git history is kept for every moved file.
3. Merge into `main` when Phase 0's definition of done is met. Nothing is in production, so no long-lived parallel branch is needed.
4. After that, use normal short-lived feature branches per phase task.

## Consequences

### Positive

- History, stars, issues and the public URL all carry over. The prototype → product evolution is visible (good for the portfolio).
- One clone runs everything. Frontend and backend change in the same PR. The OpenAPI client regenerates in the same commit.
- Agents see the whole system with one root `CLAUDE.md`.

### Negative / costs

- CI must be path-filtered (`backend/**`, `web/**`) to stay fast.
- Mixed tooling (`dotnet`, `npm`) at the root. Documented in `CLAUDE.md`.

## Alternatives considered

| Option | Why not |
| --- | --- |
| New repository | Loses history and public continuity; the prototype isn't worth isolating |
| `git worktree` in a sibling folder | Only useful to run old and new side by side. The prototype doesn't need to keep running |
| Separate frontend/backend repos | Breaks atomic API + client changes; doubles CI and issue tracking for one developer |
