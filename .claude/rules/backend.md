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
- Tenant-owned entities implement `ITenantOwned` (Kernel) with `public TenantId TenantId { get; private set; }`. Domain code never sets it:
  saving stamps the current tenant, and refuses an entity of another tenant or a changed tenant.

## Endpoints

- Minimal APIs inside the module's route group `/api/v1/<module>`. Return `TypedResults`.
- Every endpoint: `.RequirePermission(<Module>Permissions.X)`, `.WithName(...)`, `.Produces<T>()`, `.ProducesProblem(...)`.
  Resource-level checks go in the handler through `IAuthorizationService` with the resource.
- Errors are RFC 9457 ProblemDetails carrying the error `code`. Validation errors include field names.
- Request validation uses FluentValidation validators. Business rules live in the domain, not in validators.
- Lists: server-side paging (keyset for large or append-only sets), `pageSize` capped (≤ 100), sorting by an allow-listed column, permission predicate in SQL.

## Persistence

- One `internal sealed class <Name>DbContext : ModuleDbContext` per module (architecture test), registered with `AddModuleDbContext<T>(configuration, schema)`.
  Its constructor takes `(DbContextOptions<T> options, ITenantContext tenantContext)` and passes both to the base.
  That gives the module schema, snake_case names, `uuid` ids, `timestamptz` instants, application-generated keys (plain `Guid` keys too)
  and `<schema>.__ef_migrations_history`. Instants are `DateTimeOffset`.
- Entity configuration goes in `IEntityTypeConfiguration<T>` classes, or in the `ConfigureModel` override. `OnModelCreating` is sealed.
- Tenancy (ADR-0005) is automatic. Every `ITenantOwned` entity gets the named `"tenant"` query filter, and its `TenantId` becomes a concurrency token
  (UPDATE and DELETE also match the original tenant). Every connection EF Core opens gets `app.tenant_id` for row-level security.
  Read the tenant from `ITenantContext`. `TenantContext.Set` is internal to Shared.Infrastructure (its middleware, later its messaging and jobs code).
  Without a tenant, EF Core queries and saves of tenant-owned entities throw, and raw SQL sees no rows.
- Every entity declares its tenancy, or building the model fails: it implements `ITenantOwned`, or it's a global table configured with `.IsGlobal()` in `ConfigureModel`.
  - Children of a tenant-owned aggregate are `ITenantOwned` too.
  - No implicit many-to-many: map the join table as an explicit `ITenantOwned` entity.
  - `OwnsOne` stays in the owner's row. `OwnsMany` is stored with `.ToJson()`, or becomes an `ITenantOwned` entity.
  - A type derived from a global type can't be tenant-owned.
- Reads: `AsNoTracking()` and project to DTOs in the query. No lazy loading. No `Include` chains for list endpoints.
- Concurrency: `builder.HasXminConcurrencyToken()` on aggregates that have concurrent writers (a shadow property, no column).
- Raw SQL only through the DbContext's `Database.SqlQuery`, `ExecuteSql` or `FromSql`, always parameterized, so the RLS connection interceptor applies.
  Never open `Database.GetDbConnection()` yourself, and no Dapper: a connection EF Core doesn't open never gets `app.tenant_id`.
- `ExecuteUpdate` and `ExecuteDelete` go through the query filter. Never `SetProperty` on `TenantId`: only row-level security would stop it.
- Connections use session pooling. `UseModulePostgres` refuses `Multiplexing` and `No Reset On Close`. Never put transaction-mode PgBouncer in front:
  `app.tenant_id` is a session setting, and another transaction could get it.
- `IgnoreQueryFilters()` is forbidden outside allow-listed system code.

## Migrations

- `dotnet ef migrations add <Name> --project backend/src/Modules/<M>/Sgc.Modules.<M> --context <M>DbContext --output-dir Infrastructure/Migrations`
- The module needs `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets="all"`) and an `internal sealed` `IDesignTimeDbContextFactory<<M>DbContext>`
  that builds options with `UseModulePostgres("Host=design-time", <M>DbContext.Schema)` and passes `new TenantContext()` (no tenant).
  The tools create the context through it; no database is needed.
- EF generates migrations as `public` classes. Leave them so: the architecture test exempts `Migration` subclasses.
- `HasXminConcurrencyToken()` shows up in a migration as `AddColumn<uint>("xmin", type: "xid", rowVersion: true)`. The generated SQL has no statement for it. Leave it as it is.
- Every new table with `tenant_id` calls `migrationBuilder.EnableTenantRls("<schema>", "<table>")` in the same migration.
  Dropping the table drops its policy; a migration that enables it on an existing table calls `DisableTenantRls` in `Down`.
- Row-level security is forced, so it applies to the table owner too: a data backfill in a migration sees no tenant rows
  unless it sets `app.tenant_id` or the migrator role has `BYPASSRLS`.
- Inspect the SQL (`dotnet ef migrations script`) before committing. Never edit an applied migration.
- Destructive changes use expand/contract over two releases (add column → backfill → switch → drop later).

## Messaging

- Integration events are published through the Wolverine outbox inside the business transaction.
- Handlers are **idempotent** (at-least-once delivery), small and retry-safe. Tenant context is restored from the envelope.
- Event contracts evolve by addition only. A breaking change means a new event type.

## Tests

- xUnit v3 with its own `Assert` (no assertion library, rule 7), NSubstitute, Testcontainers (PostgreSQL with the pgvector image).
  Each integration test gets its own empty database from `PostgresFixture.CreateDatabaseAsync` (no Respawn).
- Unit test domain rules. Integration test each endpoint for: happy path, **403** without permission, **404** across tenants, **400** on invalid input.
- Name tests by behavior: `Submit_WhenVersionIsNotDraft_ReturnsNotEditable`.

## Banned (ADR-0015)

MediatR, AutoMapper, MassTransit, FluentAssertions, Moq, Duende packages, and any package not checked against the license policy.

Few dependencies (`CLAUDE.md`, rule 7): no package for what the BCL or a short helper does. That means hand-written mapping (no Mapster),
our own `Result`/`Error` type (no FluentResults or ErrorOr), and the BCL's `ThrowIf…` guards (`ArgumentNullException.ThrowIfNull`, `ArgumentOutOfRangeException.ThrowIfNegative`…), not guard libraries.
