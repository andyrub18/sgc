# ADR-0010: Domain events and transactional outbox with Wolverine

- **Status:** Accepted
- **Date:** 2026-12-06
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md), [ADR-0004](0004-postgresql-single-datastore.md), [ADR-0005](0005-multi-tenancy-shared-database-rls.md), [ADR-0015](0015-dependency-licensing-policy.md)

## Context

Modules must react to each other without referencing each other's internals: a version becomes
effective → Compliance creates reading to-dos, Search reindexes, Notifications emails people,
Audit records it. Side effects (emails especially) must **not** happen if the business
transaction rolls back, and **must** happen if it commits, even after a crash. We also need durable timers
(approval deadlines, effective dates, reminders) without adding a broker.

## Decision

**Use [Wolverine](https://wolverinefx.net) (MIT) with its PostgreSQL persistence and EF Core
integration for the transactional outbox, durable local queues and scheduled messages.
There's no mediator library for request handling.**

### Request handling (no mediator)

- Minimal API endpoint → feature handler (a plain class, injected) → aggregate → `SaveChangesAsync`.
- Explicit and easy to step through. A mediator adds indirection without value here.

### Domain events vs. integration events

| | Domain event | Integration event |
| --- | --- | --- |
| Lives in | `Module/Domain/Events` (internal) | `Module.Contracts/Events` (public) |
| Purpose | Something happened inside an aggregate | A fact other modules may react to |
| Delivery | Dispatched after `SaveChanges` within the same module | Through the outbox, asynchronously, at-least-once |
| Example | `VersionContentEdited` | `VersionBecameEffective { TenantId, DocumentId, VersionId, Significance }` |

- Aggregates collect events. A `SaveChanges` interceptor hands integration events to Wolverine's outbox
  **in the same database transaction** as the business change.
- Side effects that must be atomic with the change don't use events: they happen in the same handler and transaction.

### Rules for handlers

1. **Idempotent.** Delivery is at-least-once. Use natural keys or a processed-message check.
2. **Tenant-aware.** The tenant id travels on the envelope, and the pipeline restores `ITenantContext` before the handler runs.
3. **Small and retry-safe.** Wolverine retry policies with backoff. After retries run out, the message goes to the dead-letter table, which is visible in an admin page (Phase 5).
4. Integration event contracts are **versioned by addition only** (new optional fields). Breaking changes mean a new event type.

### Timers and scheduling

- One-off timers (deadlines, reminders, effective dates): Wolverine **scheduled messages**, persisted in Postgres.
- Recurring jobs (nightly review-due scan, digests): decided in Phase 3. Candidates are a hosted service with `PeriodicTimer` plus a Postgres advisory lock for single-runner election, or Quartz.NET (Apache-2.0).

## Consequences

### Positive

- Exactly the guarantees we need (atomic outbox, durable timers) with **no broker** to deploy.
- Modules stay decoupled. New reactions are new handlers.
- If we ever split a module out, Wolverine supports external transports (RabbitMQ, Azure Service Bus…) with the same handler code.

### Negative / costs

- Eventual consistency between modules. The UI must tolerate a short lag (e.g. a search index a second behind).
- Wolverine has strong conventions and code generation. The team must learn them. It's pinned and documented.

## Alternatives considered

| Option | Why not |
| --- | --- |
| MediatR + hand-rolled outbox | MediatR v13+ is commercial; a hand-rolled outbox and scheduler is significant, bug-prone work |
| MassTransit | v9+ is commercial; heavier, broker-oriented |
| CAP (DotNetCore.CAP) | Viable (MIT); weaker scheduled-message story and smaller ecosystem |
| Hangfire for everything | Job scheduler, not an outbox; LGPL core is fine, but it's an extra concept for messaging |
| RabbitMQ / Kafka | Extra infrastructure for on-prem; our volume doesn't need it |
