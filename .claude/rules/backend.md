---
paths:
  - "backend/**"
---

# Backend conventions (.NET 10)

Binding context: ADR-0002 (modules), 0004 (Postgres), 0005 (tenancy), 0007 (authz), 0010 (outbox), 0014 (audit), 0015 (licenses).

## Module layout

```text
Modules/<Name>/Sgc.Modules.<Name>/
  Domain/            aggregates, value objects, domain events. No EF Core / ASP.NET Core references
  Features/<UseCase>/ one folder per use case: endpoint mapping, request/response records, validator, handler
                     (start as a single <UseCase>.cs; split into files once it passes ~150 lines)
  Infrastructure/    <Name>DbContext, IEntityTypeConfiguration<T>, Migrations/, adapters
  <Name>Module.cs    public static Add<Name>Module(...) / Map<Name>Endpoints(...). The only public type besides Contracts
Modules/<Name>/Sgc.Modules.<Name>.Contracts/
  Events/            integration events: public sealed records, past tense (VersionBecameEffective)
  Queries/           in-process query interfaces for other modules (I<Name>Queries)
  Permissions.cs     permission constants ("<module>.<resource>.<action>")
```

## C# style

- File-scoped namespaces. `sealed` by default. `internal` for everything not in Contracts or `<Name>Module.cs`.
- Async all the way: `Async` suffix, `CancellationToken ct` as the last parameter, always passed down.
  Never `async void`, `.Result` or `.Wait()`.
- Records for DTOs and value objects. Strongly-typed IDs (`DocumentId`) for aggregate keys, generated with `Guid.CreateVersion7()`.
- Time comes from the injected `TimeProvider`. Never `DateTime.Now`/`UtcNow`. Use `DateOnly` for calendar dates (review due dates).
- Structured logging with message templates. Use `[LoggerMessage]` source generation on hot paths.
  **Never log document content, personal data or secrets.** Log ids.

## Domain

- Aggregates enforce their invariants: private setters, intention-revealing methods (`version.Submit(...)`), factory methods.
  A private parameterless constructor exists for EF only.
- Expected failures return `Result`/`Error` with a stable code (`documents.version.not_editable`). Exceptions are for bugs and infrastructure faults.
- Aggregates collect domain and integration events. They're dispatched on save (see the outbox ADR).

## Endpoints

- Minimal APIs inside the module's route group `/api/v1/<module>`. Return `TypedResults`.
- Every endpoint: `.RequirePermission(<Module>Permissions.X)`, `.WithName(...)`, `.Produces<T>()`, `.ProducesProblem(...)`.
  Resource-level checks go in the handler through `IAuthorizationService` with the resource.
- Errors are RFC 9457 ProblemDetails carrying the error `code`. Validation errors include field names.
- Request validation uses FluentValidation validators. Business rules live in the domain, not in validators.
- Lists: server-side paging (keyset for large or append-only sets), `pageSize` capped (≤ 100), sorting by an allow-listed column, permission predicate in SQL.

## Persistence

- One `internal sealed class <Name>DbContext` per module, `HasDefaultSchema("<name>")`, snake_case naming, `timestamptz`.
- Reads: `AsNoTracking()` and project to DTOs in the query. No lazy loading. No `Include` chains for list endpoints.
- Concurrency: `xmin` token on aggregates that have concurrent writers.
- Raw SQL only through the module's DbContext (so the RLS connection interceptor applies), always parameterized.
- `IgnoreQueryFilters()` is forbidden outside allow-listed system code.

## Migrations

- `dotnet ef migrations add <Name> --project backend/src/Modules/<M>/Sgc.Modules.<M> --context <M>DbContext --output-dir Infrastructure/Migrations`
- Every new table with `tenant_id` calls `migrationBuilder.EnableTenantRls("<schema>", "<table>")` in the same migration.
- Inspect the SQL (`dotnet ef migrations script`) before committing. Never edit an applied migration.
- Destructive changes use expand/contract over two releases (add column → backfill → switch → drop later).

## Messaging

- Integration events are published through the Wolverine outbox inside the business transaction.
- Handlers are **idempotent** (at-least-once delivery), small and retry-safe. Tenant context is restored from the envelope.
- Event contracts evolve by addition only. A breaking change means a new event type.

## Tests

- xUnit v3 with its own `Assert` (no assertion library, rule 7), NSubstitute, Testcontainers (PostgreSQL with the pgvector image), Respawn for resets.
- Unit test domain rules. Integration test each endpoint for: happy path, **403** without permission, **404** across tenants, **400** on invalid input.
- Name tests by behavior: `Submit_WhenVersionIsNotDraft_ReturnsNotEditable`.

## Banned (ADR-0015)

MediatR, AutoMapper, MassTransit, FluentAssertions, Moq, Duende packages, and any package not checked against the license policy.

Few dependencies (`CLAUDE.md`, rule 7): no package for what the BCL or a short helper does. That means hand-written mapping (no Mapster),
our own `Result`/`Error` type (no FluentResults or ErrorOr), and the BCL's `ThrowIf…` guards (`ArgumentNullException.ThrowIfNull`, `ArgumentOutOfRangeException.ThrowIfNegative`…), not guard libraries.
