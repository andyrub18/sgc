# Architecture Decision Records

An ADR records one significant decision: its context, the choice, and its consequences.
They're short, numbered and **immutable once accepted**. To change a decision, write a new
ADR that supersedes the old one, and set the old one's status to `Superseded by ADR-XXXX`.

- Template: [0000-template.md](0000-template.md)
- Create a new one with the `/adr` skill, or copy the template by hand.
- Statuses: `Proposed` → `Accepted` → (`Deprecated` | `Superseded by ADR-XXXX`). `Rejected` is also valid.
  When a later ADR changes only one detail, the old one becomes `Accepted, amended by ADR-XXXX`.

## Index

| # | Decision | Status |
| --- | --- | --- |
| [0001](0001-record-architecture-decisions.md) | Record architecture decisions | Accepted |
| [0002](0002-modular-monolith-dotnet.md) | Modular monolith on .NET 10 | Accepted, amended by [0019](0019-message-handlers-public-adapters-runtime-codegen.md) and [0030](0030-published-tenant-locks.md) |
| [0003](0003-monorepo-and-rewrite-strategy.md) | Monorepo layout and rewrite strategy | Accepted, amended by [0017](0017-dotnet-sdk-pin-and-tools-at-repository-root.md), [0018](0018-task-branches-merged-continuously.md) and [0029](0029-solution-file-at-the-repository-root.md) |
| [0004](0004-postgresql-single-datastore.md) | PostgreSQL as the single datastore | Accepted |
| [0005](0005-multi-tenancy-shared-database-rls.md) | Multi-tenancy: shared database, tenant column, row-level security | Accepted, amended by [0019](0019-message-handlers-public-adapters-runtime-codegen.md) |
| [0006](0006-authentication-keycloak-oidc-bff.md) | Authentication delegated to Keycloak (OIDC) behind a cookie BFF | Accepted, amended by [0021](0021-session-cookie-keeps-the-id-token.md) and [0027](0027-keycloak-sends-the-invitation.md) |
| [0007](0007-authorization-scoped-rbac-positions.md) | Authorization: in-app scoped RBAC anchored on positions | Accepted, amended by [0024](0024-endpoints-without-a-permission.md) and [0028](0028-permission-reach-and-built-in-tenant-admin.md) |
| [0008](0008-document-lifecycle-and-versioning.md) | Document lifecycle: status on the version, effective version pointer | Accepted |
| [0009](0009-approval-workflow-engine.md) | Own stage-based approval workflow engine | Accepted |
| [0010](0010-domain-events-outbox-wolverine.md) | Domain events and transactional outbox with Wolverine | Accepted |
| [0011](0011-search-postgres-first.md) | Search: Postgres full-text first, pgvector later | Accepted |
| [0012](0012-frontend-react-spa.md) | Frontend: React SPA (Vite + TanStack Router) with generated API client | Accepted, amended by [0025](0025-spa-pages-served-by-a-middleware.md) and [0031](0031-plain-tables-instead-of-tanstack-table.md) |
| [0013](0013-ports-and-adapters-for-deployment-parity.md) | Ports and adapters for on-prem / SaaS parity | Accepted, amended by [0027](0027-keycloak-sends-the-invitation.md) |
| [0014](0014-tamper-evident-audit-log.md) | Tamper-evident, hash-chained audit log | Accepted, amended by [0023](0023-audit-chain-canonical-form.md) |
| [0015](0015-dependency-licensing-policy.md) | Dependency licensing policy | Accepted, amended by [0026](0026-licenses-of-build-only-dependencies.md) |
| [0016](0016-project-license-and-open-core.md) | Project license and open-core model (AGPL-3.0-only core + commercial `ee/`) | Accepted |
| [0017](0017-dotnet-sdk-pin-and-tools-at-repository-root.md) | .NET SDK pin and tool manifest at the repository root | Accepted, amended by [0029](0029-solution-file-at-the-repository-root.md) |
| [0018](0018-task-branches-merged-continuously.md) | One short-lived branch and pull request per task, merged into main continuously | Accepted |
| [0019](0019-message-handlers-public-adapters-runtime-codegen.md) | Message handlers are public adapters, compiled at runtime | Accepted |
| [0020](0020-data-protection-keys-global-table.md) | Data Protection keys are a global table | Accepted |
| [0021](0021-session-cookie-keeps-the-id-token.md) | The session cookie keeps the ID token, for sign-out | Accepted |
| [0022](0022-audit-facts-are-integration-events.md) | Audit facts are integration events, with the request's origin on the envelope | Accepted, amended by [0023](0023-audit-chain-canonical-form.md) |
| [0023](0023-audit-chain-canonical-form.md) | The audit chain's canonical form | Accepted |
| [0024](0024-endpoints-without-a-permission.md) | Endpoints without a permission | Accepted |
| [0025](0025-spa-pages-served-by-a-middleware.md) | The Host serves the SPA's pages through a middleware, not a fallback endpoint | Accepted |
| [0026](0026-licenses-of-build-only-dependencies.md) | Licenses of build-only dependencies | Accepted |
| [0027](0027-keycloak-sends-the-invitation.md) | Keycloak sends the invitation, as its account set-up email | Accepted |
| [0028](0028-permission-reach-and-built-in-tenant-admin.md) | Each permission declares its reach, and Tenant Admin is built in | Accepted |
| [0029](0029-solution-file-at-the-repository-root.md) | The solution file at the repository root | Accepted |
| [0030](0030-published-tenant-locks.md) | A module may take another module's tenant lock, by its published name | Accepted |
| [0031](0031-plain-tables-instead-of-tanstack-table.md) | Plain tables instead of TanStack Table | Accepted |
