# ADR-0002: Modular monolith on .NET 10

- **Status:** Accepted, amended by [ADR-0019](0019-message-handlers-public-adapters-runtime-codegen.md) (message handlers are public static adapters, an exception to rule 4)
  and [ADR-0030](0030-published-tenant-locks.md) (a module may take another module's tenant lock, by its published name, an addition to rule 2)
- **Date:** 2026-12-06
- **Related:** [ADR-0003](0003-monorepo-and-rewrite-strategy.md), [ADR-0010](0010-domain-events-outbox-wolverine.md), [prototype architecture](../archive/prototype/architecture.md)

## Context

- The backend is being rewritten in .NET, both as a real product and as a portfolio piece.
- On-premise installs must be simple: customers' IT teams should run **one application container plus PostgreSQL**.
- One main developer. Operating microservices (service discovery, distributed transactions, N pipelines) would eat the whole budget.
- The domain splits naturally into areas (organization, documents, workflows, compliance…) that should evolve independently.
  The prototype's "slices with public APIs" idea already described this.
- Installed SDKs: .NET 10 (LTS, Nov 2025) and .NET 11 (STS, Nov 2026). STS releases now get 24 months of
  support, so both reach end of support around November 2028.

## Decision

Build SGC as a **modular monolith**: one deployable ASP.NET Core host made of strictly bounded modules.
Target **.NET 10**, pinned with `global.json`, and plan the move to .NET 12 (the next LTS) when it ships.

### Modules (bounded contexts)

| Module | Owns |
| --- | --- |
| `Tenancy` | Tenants, branding, tenant settings, licensing |
| `Identity` | Local user records linked to IdP subjects, profiles, preferences, JIT provisioning |
| `Organization` | Org units (tree), positions, assignments, groups, delegations |
| `Access` | Permissions catalog, roles, scoped role assignments, effective-permission evaluation |
| `Documents` | Document types, folders, documents, versions, templates, attachments |
| `Workflows` | Workflow definitions, instances, approval tasks, deadlines and escalation |
| `Compliance` | Reading assignments, acknowledgements, review cycles, compliance reports |
| `Notifications` | In-app notifications, email composition and dispatch, templates, preferences, digests |
| `Search` | Indexing projections and query (full-text, later hybrid) |
| `Audit` | Hash-chained audit log, export |
| `AI` *(Phase 6)* | Assistants, embeddings, retrieval |

Modules are added when their phase starts. Phase 0 creates only `Tenancy`, `Identity` and `Audit`.

### Structure and rules

```text
backend/src/Modules/Documents/
├── Sgc.Modules.Documents/              # internal implementation
│   ├── Domain/                         # aggregates, value objects, domain events (no EF/ASP.NET refs)
│   ├── Features/                       # vertical slices: one folder per use case
│   │   └── SubmitVersion/              #   Endpoint, Request/Response, Handler, Validator
│   ├── Infrastructure/                 # DbContext, EF configurations, migrations, adapters
│   └── DocumentsModule.cs              # DI registration + endpoint mapping
└── Sgc.Modules.Documents.Contracts/    # PUBLIC surface: integration events, query interfaces, DTOs
```

1. **A module may reference only other modules' `*.Contracts` projects.** Never their implementation.
2. **Each module owns its data:** its own `DbContext` and its own Postgres schema (`documents`, `workflows`…).
   No module queries another module's tables. Cross-module reads go through Contracts query
   interfaces (in-process). Cross-module reactions go through integration events ([ADR-0010](0010-domain-events-outbox-wolverine.md)).
3. **Domain code is persistence-ignorant.** `Domain/` doesn't reference EF Core or ASP.NET Core.
4. **Implementation types are `internal`.** Only `*Module.cs` registration and Contracts are public.
5. These rules are **enforced by architecture tests** (ArchUnitNET) that run in CI.

### Shared code

- `Sgc.Shared.Kernel`: primitives only (strongly-typed IDs base, `Result`, error types, clock abstraction, domain event base). No infrastructure.
- `Sgc.Shared.Infrastructure`: tenancy plumbing, EF conventions and interceptors, outbox setup, ports and adapters ([ADR-0013](0013-ports-and-adapters-for-deployment-parity.md)).
- The shared projects must stay small. Business logic in shared code is a review blocker.

## Consequences

### Positive

- One process, one deploy, one database: trivial on-premise, cheap SaaS.
- In-process calls and real transactions inside a module. No distributed consistency problems.
- Boundaries are enforced by tests, so a module could later be extracted if scale ever demands it.

### Negative / costs

- Discipline is required: it's easy to "just reference" another module. The architecture tests are the guardrail.
- One scaling unit. That's acceptable at the target scale (≤ ~10k users per tenant).

## Alternatives considered

| Option | Why not |
| --- | --- |
| Microservices | Operational cost far beyond a solo team; makes on-prem installs painful |
| Layered monolith (Controllers/Services/Repositories) | No domain boundaries; turns into a "big ball of mud" as scope grows |
| .NET 11 (STS) | Same end-of-support date as .NET 10, but less mature ecosystem support today, and enterprise buyers ask for "LTS" |
