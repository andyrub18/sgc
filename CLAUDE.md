# SGC

Process and compliance hub (document control) for regulated organizations: SOPs, policies,
approval workflows routed by the org chart, read-and-acknowledge, tamper-evident audit.
Trilingual (**French default**, Haitian Creole, English). Ships as SaaS and on-premise from one codebase.

**Status:** rewrite in progress, from a TypeScript prototype to a **.NET 10 modular monolith with a React SPA**.
Current phase: **Phase 0 (Foundations)**, see `docs/phases/00-foundations.md`.
The prototype UI now lives in `web/` but still has TanStack Start code; it doesn't build until task G1 turns it into a Vite SPA. The prototype as it was is at tag `prototype-ts`.

## Read before working

- `docs/vision.md`: product, scope, and the **domain glossary**. Use its terms in code, UI and docs (Position, Assignment, Version, Effective version, Acknowledgement…).
- `docs/adr/`: **accepted ADRs are binding.** If a task seems to require deviating, stop and propose a new ADR (`/adr`) instead of coding around it.
- `docs/phases/`: the current phase spec is the backlog. Implement only what it lists. Put anything else under its "Follow-ups" section.
- `docs/UI.md`: UI guidelines (responsive, light/dark, design tokens, accessibility).
- `docs/archive/prototype/`: history only. Never implement from it.

## Repository layout (after Phase 0)

```text
backend/   .NET solution: Sgc.slnx, src/{Sgc.AppHost, Sgc.Host, Sgc.MigrationService, Shared/*, Modules/<Name>/*}, tests/*
web/       React SPA: Vite, TanStack Router/Query/Table/Form, Tailwind v4, Paraglide (messages/{fr,ht,en}.json), TipTap
deploy/    Keycloak realm, Postgres init scripts, the images' smoke test (container/), (later) compose/helm
Dockerfile the images sgc (Host + SPA) and sgc-migrations (I6)
docs/      vision, adr, phases, archive
```

## Commands

> These become valid during Phase 0. Update this section in task J1 if anything differs.

- Once per clone: `dotnet tool restore` (pinned `dotnet-ef` and the Aspire CLI that the AppHost builds with, from `/.config/dotnet-tools.json`).
- Whole stack (Postgres, Keycloak, Mailpit, API, web): `dotnet run --project backend/src/Sgc.AppHost`
- Backend:
  - `dotnet build backend/Sgc.slnx`
  - `dotnet test backend/Sgc.slnx` (needs Docker for Testcontainers)
  - `dotnet format backend/Sgc.slnx`
- New migration: `dotnet ef migrations add <Name> --project backend/src/Modules/<M>/Sgc.Modules.<M> --context <M>DbContext --output-dir Infrastructure/Migrations`
- Web (run inside `web/`):
  - `npm ci`, `npm run dev`
  - `npm run check` (Biome), `npm run typecheck`, `npm test`, `npm run build`
  - `npm run api:gen` regenerates the typed API client after backend endpoint changes. Commit the result.

## Non-negotiables

1. **Tenant isolation.** Every tenant-owned table has `tenant_id`, an EF query filter and a Postgres RLS policy (`EnableTenantRls`).
   Never take a tenant id from request input. Never call `IgnoreQueryFilters()` outside allow-listed system code. ([ADR-0005](docs/adr/0005-multi-tenancy-shared-database-rls.md))
2. **Authorization on every endpoint.** `RequirePermission(...)` at the endpoint, resource checks in handlers, list filtering in SQL. Never filter after paging in memory. ([ADR-0007](docs/adr/0007-authorization-scoped-rbac-positions.md))
3. **Module boundaries.** A module references only other modules' `*.Contracts`. No cross-schema queries. Implementation types are `internal`. ([ADR-0002](docs/adr/0002-modular-monolith-dotnet.md))
4. **Side effects through the outbox.** Cross-module reactions, emails and audit facts are integration events published in the same transaction. Handlers are idempotent. ([ADR-0010](docs/adr/0010-domain-events-outbox-wolverine.md))
5. **Audit meaningful actions:** security, configuration, lifecycle, decisions, acknowledgements, exports. ([ADR-0014](docs/adr/0014-tamper-evident-audit-log.md))
6. **Three languages.** Every user-facing string goes in `web/messages/fr.json`, `ht.json` and `en.json` (and in backend resources for emails). No hardcoded UI text.
   You may draft Haitian Creole, but list drafted HT strings in the PR description under **"Creole review needed"**.
7. **Dependencies: few, and only when earned.** If a short piece of our own code does the job, write it instead of adding a package.
   Packages are for hard problems (rich-text editing, diagram canvas, OIDC, cryptography, database drivers), and they're added in the phase that needs them, not ahead.
   Justify each new package in the PR (what it saves us, its size). Check the license first ([ADR-0015](docs/adr/0015-dependency-licensing-policy.md)).
   Pin exact versions. No new infrastructure service without an ADR.
8. **License boundary.** The core is `AGPL-3.0-only`. Enterprise-only features (SAML/LDAP/SCIM, SaaS control plane, signed evidence packages and audit anchoring,
   scheduled reports, AI) go **only** in `backend/src/Ee/*` and `web/src/ee/*` (commercial license). Core code never references `ee/` code. ([ADR-0016](docs/adr/0016-project-license-and-open-core.md))
9. **Secrets:** never read, print or commit `.env*`, `appsettings.*.local.json`, user-secrets, keys or certificates. Dev credentials live only in the dev realm export and the README.

## How to work

- **Plan first** for anything non-trivial: list the files to touch, the tests to add and the ADRs involved, then implement. Keep changes scoped to the task.
- **Tests are part of the task:**
  - unit tests for domain logic;
  - integration tests (Testcontainers Postgres) for anything touching persistence, tenancy, authorization or messaging;
  - component tests for non-trivial UI.
- **Before saying "done":** build, tests and format/lint all pass. API client regenerated if endpoints changed. Phase checkbox ticked. ADR index updated if you added an ADR.
  Report what you ran and the results honestly, including failures.
- **Git** ([ADR-0018](docs/adr/0018-task-branches-merged-continuously.md)): one short-lived branch per task from `main` (`feat/p0-c1-…`, `docs/…`, `fix/…`).
  Conventional Commits (`feat(documents): …`, `fix(tenancy): …`). Don't commit or push unless asked.
  When you push a branch, open a pull request into `main` (`gh pr create`); the project owner merges.
- **When unsure** about product behavior, check `docs/vision.md`, then ask. Don't invent business rules.

## Agent tooling in this repo

- **Path-scoped rules** in `.claude/rules/`: `backend.md` (loads for `backend/**`), `web.md` (`web/**`), `docs.md` (`docs/**`).
- **Skills:**
  - `/adr`: draft a new ADR
  - `/phase-spec`: write the next phase spec
  - `/new-module`: scaffold a backend module
  - `/add-feature`: implement one end-to-end vertical slice
- **Subagents:**
  - `architecture-reviewer`: ADR/boundary/tenancy/authz review of a diff
  - `i18n-reviewer`: FR/HT/EN completeness and hardcoded strings
