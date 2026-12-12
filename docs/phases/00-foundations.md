# Phase 0: Foundations

- **Status:** Done (2026-12-12)
- **Branches:** one per task from `main`, each merged through a pull request ([ADR-0018](../adr/0018-task-branches-merged-continuously.md)).
  A1–A5 and B1–B4 were merged together from `v2/foundations` (pull request #2).
- **Implements:** ADR-0002, 0003, 0004, 0005, 0006, 0010, 0012, 0014, 0015 (partially: the parts listed below), 0022

## 1. Goal

A **walking skeleton**: the smallest end-to-end slice that exercises every cross-cutting concern
(monorepo, Aspire, Postgres with RLS, Keycloak sign-in through the BFF, tenancy, modules, outbox,
audit chain, generated API client, migrated React shell, CI). Every later phase then only adds business features.

### Exit demo (script)

1. `dotnet run --project backend/src/Sgc.AppHost` starts Postgres, Keycloak, Mailpit, the migration service, the API and the web app. The Aspire dashboard shows them all healthy.
2. Open the web URL. The public landing page (the prototype's login panel) shows **Sign in**.
3. Sign in as `admin@demo.test` on the Keycloak page. You land on the dashboard showing the **demo tenant's name**, the product tour opens (first sign-in), and the UI language is French.
4. Switch to Haitian Creole, then English. Every visible string changes. Switch the theme to dark.
5. Settings → Branding: change the display name and accent color, then save. The sidebar and accent update immediately.
6. Audit log: entries for *sign-in* and *branding changed* (with before/after) are listed. **Verify chain** reports ✅.
7. Sign out, then sign in as `reader@demo.test`. Settings → Branding is read-only (403 from the API on save; the UI hides the button).
8. CI on the PR is green: backend build and tests (architecture, unit, integration), web check, typecheck, tests and build, API-client drift check, container build.

## 2. Scope

**In:** everything needed for the exit demo, plus the quality gates in §5.

### Out (later phases)

- Org units, positions, roles and scoped permissions (**Phase 1**). Phase 0 has a *temporary* permission resolver.
- Invitations and emails sent by SGC (Phase 1). Mailpit only receives Keycloak's emails for now.
- Documents, files, search (Phase 2).
- SaaS host-based tenant resolution (built only as an interface with tests), Keycloak theme, on-prem compose, licensing (Phase 5).
- Production hosting or deployment.

## 3. Target layout at the end of Phase 0

```text
global.json  .config/dotnet-tools.json  # at the repository root (ADR-0017)
backend/
├── Sgc.slnx  Directory.Build.props  Directory.Packages.props
├── src/
│   ├── Sgc.AppHost/                 # Aspire orchestration (dev only)
│   ├── Sgc.ServiceDefaults/         # OpenTelemetry, health checks, resilience
│   ├── Sgc.Host/                    # API + BFF + SPA hosting (composition root)
│   ├── Sgc.MigrationService/        # runs migrations as migrator role, seeds dev data, exits
│   ├── Shared/Sgc.Shared.Kernel/
│   ├── Shared/Sgc.Shared.Infrastructure/
│   └── Modules/
│       ├── Tenancy/  Sgc.Modules.Tenancy/  Sgc.Modules.Tenancy.Contracts/
│       ├── Identity/ Sgc.Modules.Identity/ Sgc.Modules.Identity.Contracts/
│       └── Audit/    Sgc.Modules.Audit/    Sgc.Modules.Audit.Contracts/
└── tests/                           # each test project is created with its first test
    ├── Sgc.ArchitectureTests/
    ├── Sgc.Shared.Tests/            # Kernel, Infrastructure and ServiceDefaults unit tests (C1)
    ├── Sgc.IntegrationTests/        # Testcontainers Postgres, from C2 on
    ├── Sgc.Modules.Tenancy.Tests/   # with the first Tenancy unit test (E1)
    └── Sgc.Modules.Audit.Tests/     # with the first Audit unit test (F3)
web/                                  # React SPA (moved from repo root)
deploy/
├── keycloak/sgc-dev-realm.json
└── postgres/init/01-roles.sql
Dockerfile
.github/workflows/{backend.yml, web.yml, container.yml}
```

## 4. Workstreams and tasks

### A. Repository restructure ([ADR-0003](../adr/0003-monorepo-and-rewrite-strategy.md))

- [x] **A1** Commit the prototype's WIP on `documents`, tag it `prototype-ts`, and branch `v2/foundations` **from the tag**
  (`main` lacks the layout and product-tour commits). *Push the branches and tag when ready to publish.*
- [x] **A2** `git mv` the app into `web/`: `src/`, `public/`, `messages/`, `project.inlang/`, `package.json`, `package-lock.json`, `tsconfig.json`, `vite.config.ts`, `biome.json`.
  Delete: `drizzle/`, `drizzle.config.ts`, `.cta.json`, `src/db/`, `src/integrations/better-auth/`, `src/lib/auth/`, `src/lib/document/`, `src/routes/api/`, `src/server.ts`.
  *Done 2026-12-06. The `.gitignore` entry for generated Paraglide output moved to `/web/src/paraglide`.
  The web app doesn't build again until G1 rewires the files that imported deleted code (listed in G1).*
- [x] **A3** Root `.gitignore`: add .NET (`bin/`, `obj/`, `*.user`, `.vs/`), `**/appsettings.*.local.json`, `web/dist/`, `backend/src/Sgc.Host/wwwroot/` (build output), `.claude/settings.local.json`, `CLAUDE.local.md`.
  Add a root `.editorconfig` (C# conventions; tabs for web, matching Biome) and `.gitattributes` (`* text=auto eol=lf`).
  *Done 2026-12-06. The C# rules were checked on a throwaway project: naming, file-scoped namespaces, sealing, token forwarding.*
- [x] **A4** Rewrite `README.md`: what SGC is, status, quickstart (prerequisites: .NET 10 SDK, Node 24+, Docker), links to docs.
  Include a license section (AGPL-3.0-only core, commercial `ee/`, with the copyright holder's legal name). `LICENSE` (AGPL-3.0 text) is already added per [ADR-0016](../adr/0016-project-license-and-open-core.md).
  *Done 2026-12-06. The quickstart is marked as working once Phase 0 is complete. D1 adds the dev accounts to the README, and J1 checks the commands.*
- [x] **A5** Delete `.github/copilot-instructions.md` (its old rules contradicted the new conventions; `CLAUDE.md` is the single source).

**Acceptance:** `git log --follow web/src/components/SideBar.tsx` shows the prototype history. No prototype server code remains.

### B. Backend skeleton ([ADR-0002](../adr/0002-modular-monolith-dotnet.md))

- [x] **B1** `global.json` **at the repository root** ([ADR-0017](../adr/0017-dotnet-sdk-pin-and-tools-at-repository-root.md)) pins SDK 10.0.x (`rollForward: latestFeature`).
  `Directory.Build.props`: `net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `RestorePackagesWithLockFile=true`,
  `EnforceCodeStyleInBuild=true` (so the `.editorconfig` style and naming rules fail the build) and `GenerateDocumentationFile=true` with `CS1591` in `NoWarn` (required for the unused-`using` rule IDE0005).
  `Directory.Packages.props`: Central Package Management with transitive pinning.
  *Done 2026-12-06. Checked with a throwaway project: SDK 10.0.404 resolves from the root, a clean build has zero warnings,
  style violations fail the build, a per-project package version is rejected (NU1008), and a CI-mode locked restore passes.
  Also sets the ADR-0016 metadata (`PackageLicenseExpression=AGPL-3.0-only`, authors, copyright).*
- [x] **B2** Create the projects in §3 and the solution `Sgc.slnx`. Project references follow the module rules (Host → modules; modules → Kernel, Infrastructure, and other modules' Contracts only).
  *Done 2026-12-06. 13 projects. The two other test projects come with their first tests: Microsoft Testing Platform (the runner set in `global.json`) fails a project that runs no tests.
  Aspire 17: the AppHost is a plain .NET project with `Aspire.Hosting.AppHost` and `Aspire.Hosting.Dotnet`, adds projects with `AddDotnetProject` by path,
  and builds with the Aspire CLI pinned in the root tool manifest (`AspireCliInvocationMode=Dnx`; `dotnet tool restore` first; checked on a machine without Aspire).
  The Host serves `/health/live`; the migration service exits 0 and the Host waits for it.*
- [x] **B3** Module registration convention: each module exposes one public static class, e.g. `TenancyModule.AddTenancyModule(IServiceCollection, IConfiguration)` and `TenancyModule.MapTenancyEndpoints(IEndpointRouteBuilder)`. Everything else is `internal`.
  *Done 2026-12-06. Enforced by two architecture tests (see I1).*
- [x] **B4** `.config/dotnet-tools.json` **at the repository root** (ADR-0017) with `dotnet-ef` pinned.
  *Done 2026-12-06: `dotnet-ef` 10.0.15 (11.x goes with EF Core 11 and .NET 11), plus `aspire.cli` 17.0.1, kept equal to the Aspire packages.*

**Acceptance:** `dotnet build backend/Sgc.slnx` passes with zero warnings. `dotnet test` runs (even if few tests exist yet).

### C. Cross-cutting infrastructure (`Sgc.Shared.*`)

- [x] **C1 IDs and time:** a strongly-typed ID pattern (`readonly record struct TenantId(Guid Value)` with `New()` → `Guid.CreateVersion7()`), with an EF value-converter convention. `TimeProvider` is registered, and `DateTime.Now`/`UtcNow` are banned by an analyzer rule or architecture test.
  *Done 2026-12-06. IDs implement `IStronglyTypedId<TSelf>` (Kernel) and reject `Guid.Empty`, so a missing tenant can't turn into a shared `tenant_id` (C3). A DbContext calls `configurationBuilder.AddStronglyTypedIds(assembly)` in `ConfigureConventions`,
  which maps every ID type in that assembly and in Kernel to `uuid`, nullable ones included. Adds EF Core 10.0.15 to Shared.Infrastructure, and the Npgsql provider to the tests only (C2 brings it to the modules).
  `AddSharedInfrastructure()` registers `TimeProvider.System` in the Host and the migration service, and is the only code allowed to read it.
  The ban is an architecture test, not an analyzer package: it reads the IL of every `Sgc.*` assembly with Mono.Cecil (already brought in by ArchUnitNET),
  so lambdas, async methods, method groups and top-level statements are covered; ArchUnitNET alone missed a read in `Program.cs`.
  Unit tests are in the new `Sgc.Shared.Tests` project.*
- [x] **C2 Persistence conventions:**
  - snake_case naming (`EFCore.NamingConventions`), one schema per module, `timestamptz`, `xmin` concurrency token helper;
  - per-module migrations history table (`__ef_migrations_history` in the module schema).

  *Done 2026-12-06.*
  - *A module's DbContext derives from `ModuleDbContext(options, schema)`: default schema, the assembly's entity configurations, ids as `uuid`
    (from the module, its Contracts and Kernel), `DateTimeOffset` and `DateTime` as `timestamptz`, and keys generated by the application, plain `Guid` keys included.
    `OnModelCreating` and `ConfigureConventions` are sealed, so a module can't skip them; it configures the rest in `ConfigureModel`.
    The constructor throws if the options keep the migrations history in another schema, and schema names must be lowercase identifiers.*
  - *`AddModuleDbContext<T>(configuration, schema)` reads `ConnectionStrings:sgc` when the context is first resolved, so the Host still starts without a database until H1.
    It goes through `UseModulePostgres`: Npgsql, snake_case names, and `<schema>.__ef_migrations_history`.*
  - *`HasXminConcurrencyToken()` adds a `uint` shadow property mapped to `xmin`, with no column.*
  - *Architecture tests: at most one DbContext per module, derived from `ModuleDbContext`; EF migrations, which EF generates as public, are exempt from the public-type rule.*
  - *For E1: `dotnet ef migrations add` needs `Microsoft.EntityFrameworkCore.Design` and a design-time factory in the module (written down in `backend.md` and `/new-module`).*
  - *`Sgc.IntegrationTests` starts with Testcontainers (`pgvector/pgvector:0.8.7-pg18`, one fresh database per test).
    It checks the history table location, column names and types, UTC round trips, an `xmin` conflict, and a child entity added to a loaded aggregate.*
  - *Packages: `EFCore.NamingConventions` 10.0.1 (Apache-2.0); `Testcontainers.PostgreSql` 4.17.0 (MIT, tests only).
    The Npgsql provider moves from the tests to Shared.Infrastructure, together with the ASP.NET Core framework reference that `IConfiguration` needs.*
- [x] **C3 Tenancy plumbing** ([ADR-0005](../adr/0005-multi-tenancy-shared-database-rls.md)):
  - `ITenantContext`, resolution middleware (`Single` mode implemented; a `Host` strategy exists behind the interface with unit tests);
  - `ITenantOwned` with the global query-filter convention, and a `SaveChanges` tenant stamping/guard interceptor;
  - the RLS `DbConnectionInterceptor` (`set_config('app.tenant_id', …)`) and the migration helper `EnableTenantRls(schema, table)`.

  *Done 2026-12-07.*
  - *`ITenantOwned` is in Kernel. `ITenantContext` and its scoped `TenantContext` can be set once per scope; reading it without a tenant throws (fail closed).
    `TenantContext.Set` is internal to Shared.Infrastructure, and an architecture test keeps `TenantContext` the only `ITenantContext` implementation.*
  - *`AddTenantResolution(configuration)` and `UseTenantResolution()`: `Tenancy:Mode` picks the strategy, with options checked at startup. `Single` (default) is implemented.
    The `Host` strategy (`{slug}.{SaasDomain}`) exists with unit tests, but startup refuses `Host` mode until Phase 5 checks the user's tenant (see Follow-ups).
    The middleware maps the slug to a tenant through `ITenantDirectory` and answers 404 for an unknown tenant. **E1** implements the directory in the Tenancy module,
    adds the `Tenancy` settings and puts `UseTenantResolution()` in the Host pipeline, before authentication.*
  - *`ModuleDbContext` takes the `ITenantContext`. After `ConfigureModel`, it adds a named `"tenant"` query filter to every root `ITenantOwned` entity
    and makes its `TenantId` a concurrency token, so an UPDATE or DELETE also matches the original tenant, even where row-level security doesn't apply.*
  - *Every entity declares its tenancy (`ITenantOwned`, or `IsGlobal()` for a global table), or building the model fails. The model also fails on an implicit many-to-many join,
    an owned collection in a table of its own, and a tenant-owned type derived from a global one: each would be a table without `tenant_id`.*
  - *`UseModulePostgres` adds two stateless interceptors that read the tenant from the context being used. The `ModuleDbContext` constructor refuses options without them.
    One stamps the tenant on new entities and refuses another tenant's entity or a changed tenant. The other runs `set_config('app.tenant_id', …)` on every connection EF Core opens,
    with an empty value when there is no tenant, so a pooled connection never keeps the previous tenant.
    `UseModulePostgres` also refuses `Multiplexing` and `No Reset On Close`, where one session's `app.tenant_id` could reach another.*
  - *`EnableTenantRls` / `DisableTenantRls` (names checked as lowercase identifiers). The policy reads `NULLIF(current_setting('app.tenant_id', true), '')::uuid`,
    so an unset or empty setting matches no row instead of failing the cast.*
  - *Integration tests run as a role without superuser rights (a superuser bypasses row-level security). They cover each layer alone and both together: EF and raw SQL,
    stamping, the guard, a `WITH CHECK` violation, no tenant, `ExecuteUpdate` and `ExecuteDelete`, an overwrite stopped by the concurrency token alone,
    and the policy being enabled and forced.*
  - *Reviewed by `architecture-reviewer`. What it found for later tasks is noted under C4, C5, E1, H1, H3, I1 and I2.*
- [x] **C4 Errors and validation:**
  - `Result<T>`/`Error` in Kernel, mapped to RFC 9457 ProblemDetails (`AddProblemDetails`, global exception handler with no stack traces outside Development);
  - FluentValidation through a generic endpoint filter, giving `400` with field errors.

  *Done 2026-12-07.*
  - *Kernel: `Error` (kind, a code checked as lowercase dot-separated segments, an English description that reaches the client as `detail`)
    and `Result` / `Result<T>`, with conversions so that a method can `return error;` or `return value;` (`Result.Success(value)` for an interface-typed value).*
  - *`error.ToProblem()` maps `Invalid`, `NotFound`, `Conflict` and `Forbidden` to 400, 404, 409 and 403, with a `code` member.
    With `AddErrorHandling()` and `UseErrorHandling()`, a client that accepts JSON gets a problem body with a `code` and a `traceId` from `ToProblem()`,
    from a status the framework set (`http.<reason>`: unknown route, 405, 401) and from an exception. Plain-text and HTML clients may get the framework's own bodies.
    Outside Development, an unhandled exception is a 500 without its message or stack trace, and a `BadHttpRequestException` keeps its status.
    In Development the developer exception page shows the details. Another `AddProblemDetails` customization can't remove the code,
    and `UseErrorHandling()` fails at startup without `AddErrorHandling()`. The Host calls both.*
  - *Validation is our own code instead of FluentValidation (the owner's decision on 2026-12-07, `CLAUDE.md` rule 7): `IRequestValidator<TRequest>`, `ValidationErrors`
    (at most one code per camelCase field; `Required`, `Length`, `Range`, `Matches`, `Add`), `AddRequestValidators(assembly)` and the `WithRequestValidation()` filter for a route group.
    A failure is a 400 problem with the code `validation.failed` and `errors` mapping each field to its code (`validation.required`, `.length`, `.range`, `.format`, or a module's own).
    The web app translates codes, so the server has no messages to localize. A `Nullable<T>` argument is validated as a `T`; a null argument isn't validated.
    `WithRequestValidation()` marks the endpoints it covers, and `FindUnvalidatedEndpoints` lists the endpoints whose request has a validator but no mark.*
  - *The tenant resolution middleware answers an unknown tenant with a 404 problem whose code is `tenancy.tenant.not_found` (from C3).*
  - *Tests run a real Kestrel app on a free port, so no test server package is needed. They cover the status mapping, problem bodies, exceptions in both environments,
    malformed JSON, unknown routes and validation (argument positions, several validated arguments, `Nullable<T>`, an optional body).
    Removing each piece of Shared.Infrastructure in turn made a test fail; the Host's wiring gets its tests in I2.*
  - *Reviewed by `architecture-reviewer`. What it found for later tasks is noted under C6, D4, G3 and I2.*
  - *OneOf and Ardalis.SmartEnum were considered and set aside with the owner: every OneOf use in the reference project was an error-or-value pair,
    which `Result<T>` already is, and one central SmartEnum list of codes would cross module boundaries.
    Instead each module lists its errors in a `<Name>Errors` class (`backend.md`, Domain), and G8 tests that each code has its messages.
    C# 15 unions need .NET 11; revisit them with the next LTS.*
- [x] **C5 Messaging** ([ADR-0010](../adr/0010-domain-events-outbox-wolverine.md)):
  - Wolverine with PostgreSQL durable storage (its own `wolverine` schema, **created by the migration service, not at host startup**) and EF Core transactional outbox;
  - the tenant id is propagated on envelopes and restored in handlers;
  - a `SaveChanges` interceptor publishes collected integration events to the outbox.

  *From C3:*
  - *register the outbox interceptor after the tenant interceptors, so the tenant guard has run before events are published;*
  - *a handler restores the tenant before its DbContext opens a connection, since `app.tenant_id` is set when the connection opens.
    `TenantContext.Set` is internal, so the code that restores it lives in Shared.Infrastructure;*
  - *Wolverine entities mapped into a module DbContext are global: configure them with `IsGlobal()`, or building the model fails.*

  *Done 2026-12-07.*
  - *Kernel:
    - `IIntegrationEvent`, `IHasIntegrationEvents` and `AggregateRoot`, whose `Raise(…)` collects an aggregate's events.*
  - *Shared.Infrastructure:
    - `AddMessaging()` for the Host;
    - `AddMessageHandlers(assembly)` for modules;
    - `MessagingRegistration.CreateMessageStorageAsync` for the migration service.*
  - *Wolverine 6.67.1:
    - packages `WolverineFx.Postgresql`, `WolverineFx.EntityFrameworkCore` and `WolverineFx.RuntimeCompilation`, all MIT. Their transitive packages are MIT, Apache-2.0, BSD-3-Clause or PostgreSQL.
    - It keeps its inbox and outbox in the `wolverine` schema of the shared database.
    - The Host never creates that schema (`AutoBuildMessageStorageOnStartup = None`), and it refuses to start without it.
      The migration service creates it, and running it again changes nothing.*
  - *The outbox:
    - Every `ModuleDbContext` maps Wolverine's envelope tables (global and excluded from migrations).
    - It has the outbox interceptor, after the tenant interceptors (the constructor checks the order).
    - `SaveChangesAsync` stores the events of tracked aggregates as envelope rows in the save's transaction. Once that transaction commits, the events go to durable local queues.
    - A failed save stores nothing, and the aggregates keep their events.
    - In a caller's transaction, the events wait for `CommitAsync`. A rollback drops them, and so does disposing the transaction without a commit.
    - EF Core doesn't report every way a save or a transaction ends. So each save first discards what an unfinished save left behind,
      and envelopes are handed over only when the very transaction that stored them commits.
    - A synchronous `SaveChanges` with events to store, a synchronous `Commit` with events waiting, and a save with events inside a `TransactionScope` throw
      instead of losing events or publishing early. The synchronous `Commit` throws before committing.*
  - *The tenant:
    - The envelope carries the tenant of the scope that saved the event.
    - `MessageTenantMiddleware` restores it on the message's scope before the handler's DbContext is built.
    - An event saved without a tenant (`*DEFAULT*` on the envelope) is handled without one.
    - Any other value that isn't a tenant id goes straight to the dead-letter table, without retries.*
  - *Handlers follow [ADR-0019](../adr/0019-message-handlers-public-adapters-runtime-codegen.md), the owner's decisions of 2026-12-07:
    - they're public static `*Handler` adapters, an exception to ADR-0002 rule 4 that the architecture test allows by shape;
    - each handler has its own queue and retries (100 ms, 1 s, then 10 s, 1 min and 5 min, then the dead-letter table);
    - the generated code is compiled at runtime.
    - It also records that modules don't use Wolverine directly (an architecture test), and that Wolverine's tables are global (amending ADR-0005).*
  - *Tests:
    - Unit tests cover the aggregate base, the middleware, the outbox's guards, the interceptor order and the model mapping.
    - Integration tests (Testcontainers, as the app role under RLS) check that:
      - a handler runs in the raising tenant (query filter, RLS and stamping);
      - a failed save then a retry publishes once, and so does a concurrency conflict then a retry;
      - a later save of something else publishes nothing of a conflicting save or of an event that can't be serialized;
      - a caller's transaction waits for its commit, and a rollback publishes nothing, nor does disposing the transaction without a commit;
      - a synchronous `Commit` with events waiting commits nothing;
      - each handler of an event is retried alone;
      - a tenant-less event is handled without a tenant, and an invalid envelope tenant goes straight to the dead-letter table;
      - the Host refuses to start without the storage;
      - creating the storage twice is safe.
    - Mutation testing caught every mutant but one, which showed that two configuration lines did nothing. They're removed.*
  - *Run against a throwaway Postgres: the Host refused to start before the migration service ran, the migration service created Wolverine's nine tables, and the Host then started.*
  - *Reviewed by `architecture-reviewer`:
    - It found that a concurrency conflict, an exception while storing events, or a transaction disposed without a commit let a later save or commit publish events of a change that never committed.
    - Fixed, with a test for each. Its reproductions failed before the fix.
    - What it found for later tasks is noted under C7, I1, I6 and the Follow-ups.*

  *Fixed during E3 (2026-12-09), from E3's review: Wolverine serialized messages with its default System.Text.Json settings, which can't set a strongly-typed id's
  get-only `Value`. The first delivery hands the handler the published object, so every test passed; but a message read back from the database
  (after a restart, a scheduled retry, or a dead letter replayed) got empty ids, such as `UserSignedIn.UserId`. `AddMessaging` now gives Wolverine's
  serializer the API's `StronglyTypedIdJsonConverter`: ids are UUID strings in envelopes too. `IntegrationEventSerializationTests` round-trips each event
  through the Host's serializer (it failed before the fix), and fails when a module's event has no case there.
  An envelope stored in a development database before the fix, still waiting, would now fail to read and go to the dead-letter table.*
- [x] **C6 API conventions:**
  - `/api/v1/{module}` route groups and an `X-CSRF: 1` requirement filter on `/api`;
  - OpenAPI document at `/openapi/v1.json`, also generated at build time to `backend/artifacts/openapi/v1.json` for the drift check;
  - Scalar UI in Development only;
  - responses declare types and ProblemDetails explicitly;
  - strongly-typed IDs (C1) serialize as a plain UUID string in JSON and in the OpenAPI schema, and bind from routes and query strings (`IParsable<TSelf>`).

  *From C4: the module route group helper applies `WithRequestValidation()` once, after the CSRF filter, so that a request without `X-CSRF` is refused before validation.
  Endpoints with a validator declare `.ProducesValidationProblem()`. The OpenAPI problem schemas declare the `code` member
  (and `errors` for `validation.failed`), so the generated client types them.*

  *Done 2026-12-07.*
  - *`AddApi()` and `MapApiDocumentation()` live in Shared.Infrastructure (`Http/ApiExtensions`). `endpoints.MapApiGroup("<resource>")` maps `/api/v1/<resource>` with:
    - the `X-CSRF: 1` filter first (a 403 with `csrf.header_missing`: the request may be well formed, but nothing shows the SPA sent it), then `WithRequestValidation()`;
    - the resource as the operations' tag, and a 403 problem response.

    It takes a resource, not the module's name: E2 is `/api/v1/tenant` and D3 is `/api/v1/me`.*
  - *Strongly-typed ids: `IStronglyTypedId<TSelf>` now extends `IParsable<TSelf>`, which each id implements through `StronglyTypedId.Parse`/`TryParse`.
    An id is read as a non-empty UUID with hyphens, in either case (RFC 9562), without braces or spaces, and always written in lowercase.
    A JSON converter writes ids as UUID strings, also in collections and as dictionary keys, and refuses any other value with a 400.
    An id property that a body leaves out keeps the empty id: `errors.Required(field, id)` gives it `validation.required`.
    The document describes ids as `string`/`uuid`, in schemas, collections, and route and query parameters.*
  - *A `TenantId` is never bound from a request (ADR-0005). C6 made it parsable, so the build-time export refuses any operation that binds one (see below).*
  - *JSON reads numbers only as JSON numbers (`JsonNumberHandling.Strict`), so the document types integers as `integer` and not "integer or string".*
  - *The document (`/openapi/v1.json`, OpenAPI 3.1) is served in every environment except Production, where it would lay out the whole API
    (owner decision, 2026-12-07). Integrations use a sandbox environment, and the web client is generated from the copy the build writes. It has:
    - the title "SGC API", no `servers`, and its tags sorted by name, so that it doesn't depend on the order endpoints were mapped;
    - a required `code` on `ProblemDetails` and `HttpValidationProblemDetails`, which also has `errors`;
    - an `apiKey` security scheme `csrf` (header `X-CSRF`), on the `/api` operations only.*
  - *Build-time document: after each build that changed the Host, a library it uses, or the Host's project file, the build runs the Host with `--write-openapi-document <path>`.
    The Host writes `backend/artifacts/openapi/v1.json` and exits without starting (`TryWriteApiDocumentAsync`). The file is replaced in one move, so a failed run leaves the old one,
    and it's committed, so that an API change shows in review.
    Before writing, the export checks three rules on the mapped endpoints, and fails the build when one is broken:
    every `/api` endpoint is in a `MapApiGroup` group, every request validator runs, and no operation binds a `TenantId`.
    `Microsoft.Extensions.ApiDescription.Server` was tried and dropped: it starts the Host, whose role check and Wolverine need the database, and whose Tenancy options need a slug.
    Making it work would mean skipping those checks during generation. The owner agreed with this approach (2026-12-07).*
  - *Scalar is at `/scalar/v1`, in Development only, through `Scalar.AspNetCore`, which serves its assets from the Host.
    Its telemetry, its AI chat (Agent Scalar) and its MCP integration reach Scalar's servers, so all three are off.
    It fills in `X-CSRF: 1` from the `csrf` security scheme. A hand-written page loading Scalar from a CDN was tried first; the owner asked for the package (rule 7 is about heavy libraries
    for a tiny feature, not about avoiding the standard package for a feature the spec asks for).*
  - *Packages:
    - `Microsoft.AspNetCore.OpenApi` 10.0.15 (MIT, by Microsoft; keep it equal to the runtime), which brings `Microsoft.OpenApi` 2.13.0 (MIT): about 790 KB;
    - `Scalar.AspNetCore` 3.4.3 (MIT, by Scalar; no dependency besides ASP.NET Core): 1.9 MB, mostly the embedded UI. Scalar releases every few days.*
  - *Tests:
    - `ApiConventionsTests`: the CSRF header (missing, a wrong value, refused before validation), id binding (route, query, repeated query) and JSON
      (values, collections, dictionary keys, a left-out id), strict numbers, the document's ids, collections, integers, problems, security and title,
      the document outside Production only and Scalar in Development only (its own assets, nothing sent to Scalar),
      and the build-time document: equal to the served one, written without starting the app, refused when a rule is broken;
    - `TenantIdTests` and `ValidationErrorsTests`: parsing, and `Required` for ids;
    - `HostTests`: the Host writes the document right before `Run()`, with no endpoint mapped in between.*
  - *Reviewed by `architecture-reviewer`, whose findings are fixed above: collections of ids, tenant ids from requests, left-out ids, integer types,
    the atomic write and the build-time rules (and the hand-written Scalar page's hash, before the package replaced it).*
- [x] **C7 Observability:** ServiceDefaults with OpenTelemetry traces, metrics and logs (ASP.NET Core, HttpClient, Npgsql, Wolverine), `tenant.id` and `user.id` as attributes, and `/health/live` plus `/health/ready` (database check).

  *From C5:
  - Wolverine already tags its activities and metrics with `tenant.id` from the envelope (`*DEFAULT*` for a message without a tenant).
    Use the same attribute name for HTTP requests.
    Subscribe to Wolverine's activity source (`Wolverine`) and meter (`Wolverine:Sgc.Shared.Infrastructure`, named after the application assembly).
  - The database check can also check that the `wolverine` schema exists.
  - An event raised inside a handler is published through a new outbox with no link to the message being handled, so its trace starts afresh.
    Carry the handled envelope's correlation and causation ids over.*

  *From E1: map `/health/ready` with `.ShortCircuit()` like `/health/live`. Otherwise each probe goes through tenant resolution,
  and readiness fails whenever the default tenant can't be found.*

  *Done 2026-12-08.*
  - *`AddServiceDefaults` sets up OpenTelemetry for both processes:
    - logs with their scopes; each log record also gets `tenant.id` and `user.id` from the nearest span that has them (`SpanAttributesLogProcessor`);
    - metrics from ASP.NET Core, the runtime (`System.Runtime`), HttpClient and name resolution, Npgsql and Wolverine (`Wolverine:*`);
    - traces from ASP.NET Core (its instrumentation package), HttpClient (`System.Net.Http`, which .NET publishes itself), Npgsql, Wolverine,
      and SGC's own source (`SgcTelemetry.Source`, named `Sgc`).

    It exports over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, which the AppHost does, so the Aspire dashboard shows both processes.
    Without it nothing is exported: a production deployment sets it to its own collector.*
  - *What's left out of traces:
    - health requests, which are polled every few seconds;
    - Npgsql commands without a parent span (`BackgroundQueryFilter`). Wolverine's polling made two such traces per second, against a few requests.
      A command inside a request, a message or a span of SGC's source stays in its trace. Each migration run is one such span ("Migrate the database"),
      so the migration service's queries are recorded.*
  - *`tenant.id` and `user.id` (ADR-0005 asks for `tenant.id` on logs and traces):
    - the tenant resolution middleware tags the request's own span (`IHttpActivityFeature`) with `tenant.id`, Wolverine's name for a message's tenant;
    - it tags `user.id` from the `sgc:user_id` claim (`SgcClaimTypes.UserId`) once the rest of the pipeline has run, so after authentication, wherever it sits;
    - Wolverine tags each handler's span with the envelope's `tenant.id` before the handler runs (`*DEFAULT*` for a message without a tenant);
    - logs get both from those spans, including the error log the exception handler writes after the tenant middleware has returned.*
  - *Health:
    - `/health/live` runs the process's own check;
    - `/health/ready` runs every registered check, including the Host's database check (`AddDatabaseHealthCheck`): it connects as `sgc_app`
      and finds the `wolverine` schema, in five seconds at most;
    - both short-circuit before tenant resolution, and the AppHost now watches `/health/ready`.*
  - *Events raised by a handler (the C5 note): Wolverine already keeps them in the request's trace. It takes the parent span and the correlation id
    from the current activity, so a chain of handlers is one trace, and an event's parent span is the span of the handler that raised it (`OutboxTests`).
    Wolverine's `ConversationId` isn't linked: each event starts its own conversation, since the outbox uses a fresh Wolverine context (see Follow-ups).*
  - *The Host logs EF Core's commands at Warning: Npgsql's spans already carry the SQL. The migration service still logs them.*
  - *Packages: `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol` and `OpenTelemetry.Instrumentation.AspNetCore`, all 1.21.0 (Apache-2.0).
    They bring `System.Diagnostics.DiagnosticSource` 11.0.0, which replaces the framework's copy. HttpClient, Npgsql, Wolverine and the runtime need no package.*
  - *Tests:
    - `ServiceDefaultsTests`, through the real OpenTelemetry providers with small capture exporters: the exported spans (SGC's, Wolverine's, HttpClient's,
      and Npgsql's only inside a span), the exported metrics, logs taking `tenant.id` and `user.id` from the nearest span, health requests left out of traces,
      both health endpoints answering before tenant resolution, readiness running every check, and the names ServiceDefaults repeats from Shared.Infrastructure;
    - `RequestTelemetryTests`: `tenant.id` and `user.id` on the request span, and `tenant.id` on the request's logs, its error log included;
    - `DatabaseHealthCheckTests` (real roles): healthy once migrated, unhealthy without the `wolverine` schema or when the database can't be reached;
    - `OutboxTests`: a chain of two handlers stays in the request's trace and correlation, the second event's parent is the first handler's span,
      and both handler spans carry the tenant;
    - `DatabaseMigrationTests`: a run is one span with its queries inside;
    - `HostTests`: the Host registers the database check.*
  - *Checked in the Aspire dashboard, by driving headless Chromium: both processes' logs; request traces with their Npgsql spans and `tenant.id`
    (the `demo` tenant's id); the migration run as one trace of 21 spans; and standalone `postgresql` traces down from 103 to a handful in about a minute and a half.*
  - *Reviewed by `architecture-reviewer`, whose findings are fixed above: logs without `tenant.id` (a failed request's error log, handlers' logs),
    the missing source of SGC's own spans (no migration traces), the redundant HttpClient instrumentation package, and the parent-span claim the test didn't prove.*
- [x] **C8** Data Protection keys persisted to Postgres (in the `identity` schema).

  *Done 2026-12-08.*
  - *The Identity module gets its `IdentityDbContext` (schema `identity`), which implements `IDataProtectionKeyContext`. Microsoft's `DataProtectionKey`
    is stored in `identity.data_protection_keys`, a global table: Data Protection has one key ring for the whole application, which it reads without a tenant.
    That table wasn't in ADR-0005's list of global tables, so [ADR-0020](../adr/0020-data-protection-keys-global-table.md) adds it (accepted 2026-12-08).*
  - *`AddIdentityModule` registers Data Protection with the keys in that table and the application name `sgc`, which never changes. Data Protection would otherwise
    isolate each deployment folder's protected data, and instances deployed in different folders couldn't read each other's cookies.
    `AddIdentityPersistence` registers only the context, so the migration service doesn't run Data Protection.*
  - *The migration `Initial` takes `UPDATE` and `DELETE` on the table away from `sgc_app`, since Data Protection only reads keys and adds new ones.
    That keeps existing keys from being changed or erased. It doesn't keep them secret: reading the table is enough to forge a cookie (see Follow-ups).*
  - *The Host creates the first key when it starts, after the role check, and later starts read it. That startup step is best-effort: if it fails,
    the Host logs it and goes on, and the next use of a key tries again. Keys are stored without an XML encryptor, so the Host logs a warning when it creates one.*
  - *The Host keeps `Microsoft.AspNetCore.DataProtection` at Warning: its Debug log shows each key's XML, which holds the key itself.*
  - *Package: `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` 10.0.15 (MIT, by Microsoft; keep it equal to the runtime).*
  - *Tests:
    - `DataProtectionKeysTests` (real roles): the table is global, and `sgc_app` reads and adds keys but can't change or erase one;
      what one instance protects, another instance deployed in another folder reads, with the one key in the database;
      revoking every key, the remedy after a leak, works as `sgc_app`, and a new key takes over;
    - `DataProtectionTests` (architecture): only the Identity module configures Data Protection.*
  - *Checked live: the migration service created the schema; the Host created one key at startup and, after a restart, read it without creating another.*
  - *Reviewed by `architecture-reviewer`. Its findings are fixed above, or noted under D2, I1, I2 and the Follow-ups. The main one led to ADR-0020.*

**Acceptance:** covered by the integration tests in **I2**.

### D. Authentication and identity ([ADR-0006](../adr/0006-authentication-keycloak-oidc-bff.md))

- [x] **D1** `deploy/keycloak/sgc-dev-realm.json`:
  - realm `sgc-dev`, **registration disabled**;
  - confidential client `sgc-web` (standard flow and PKCE S256), redirect URIs for the dev origins;
  - SMTP pointed at Mailpit;
  - users `admin@demo.test`, `author@demo.test`, `reader@demo.test` with dev-only passwords documented in the README.

  *From H1:
  - Keycloak imports `deploy/keycloak/*-realm.json` only when the realm doesn't exist yet. After changing the file, delete the `sgc-keycloak-data` volume.
  - Aspire puts its containers on one network, where a resource's name is its host name, so Keycloak should reach Mailpit's SMTP at `mailpit:1025`. Not tested yet.
  - The Host gets Keycloak's URL as `services__keycloak__http__0` (from `WithReference`), for the OIDC authority in D2: `<that URL>/realms/sgc-dev`.*

  *Done 2026-12-08.*
  - *The realm `sgc-dev`: sign-up off, sign-in with the email as user name, and emails from `no-reply@demo.test` through `mailpit:1025`.*
  - *The client `sgc-web` is confidential (client secret). It allows the authorization code flow with PKCE `S256` and nothing else: no implicit flow, password grant or service account.
    Its redirect URIs are `/signin-oidc`, and its post-logout redirect URIs are `/signout-callback-oidc`, on each development origin:
    Vite (`http://localhost:3000`, the port of `npm run dev`) and the Host (`https://localhost:7180`, `http://localhost:5180`). It has no wildcard and no CORS origin.*
  - *The client secret isn't committed. The file says `${SGC_WEB_CLIENT_SECRET}`, which Keycloak replaces on import with that environment variable.
    The AppHost generates the value as the persisted parameter `sgc-web-client-secret`, like the database passwords (H1), and passes it to Keycloak.
    Without the variable, Keycloak keeps the text `${SGC_WEB_CLIENT_SECRET}` as the secret (checked). That's harmless for a realm whose passwords are in the README,
    but `deploy/keycloak/README.md` says to import the file only through the AppHost.*
  - *Keycloak's `http` endpoint is fixed at `http://localhost:8180` (it was a new port on each run). Keycloak builds the token issuer from the URL it's called on,
    and D3 keys each user on (issuer, subject): a changing port would make every user a new one after each restart.*
  - *The users have verified emails, and first and last names, so Keycloak doesn't ask for them at first sign-in.
    The README lists the accounts and their password (`CLAUDE.md` rule 9: dev credentials only in the realm file and the README).*
  - *Added for the tasks that follow, since changing the realm later means deleting the volume:
    - the realm role `sgc-admin`, given to `admin@demo.test` only, and a client mapper that puts the realm roles into the ID token as `roles`. D4 needs the role,
      and the Host keeps no access token (ADR-0006);
    - "forgot password" on, so that Mailpit receives Keycloak's emails (ADR-0006: Keycloak owns resets);
    - login pages in French by default, with English. Keycloak has no Haitian Creole translation; the Keycloak theme is Phase 5.*
  - *Checked live with Keycloak 26.8.2, by running the code flow with PKCE through `curl`:
    - each user signs in, and the ID token has `email`, `name` and `roles`, with `sgc-admin` for the admin only;
    - Keycloak refuses a request without PKCE, with `plain` PKCE, with another redirect URI or with the implicit flow; it also refuses the password grant,
      client credentials, the sign-up page, a wrong secret, and the literal placeholder as the secret;
    - under the AppHost, the realm was imported into the existing volume (Keycloak imports a realm that doesn't exist yet),
      a password reset reached Mailpit through `mailpit:1025` (the H1 note), and Keycloak answered on port 8180 on two runs in a row, with the same issuer.*
  - *Tests: `DevRealmTests` (7 tests) read the realm file and check the realm and client settings (Keycloak 26's device, CIBA and token exchange grants stay off too),
    the redirect URIs, the roles mapper, the SMTP host and the users.
    Breaking the file five ways (sign-up on, a literal secret, a wildcard redirect URI, the password grant on, `sgc-admin` for another user) made a test fail each time.*

  *For D2:*
  - *Authority `<services__keycloak__http__0>/realms/sgc-dev`, which is `http://localhost:8180/realms/sgc-dev`; client `sgc-web`.
    Pass the Host the `sgc-web-client-secret` parameter in the AppHost. The authority is plain HTTP in development, so `RequireHttpsMetadata = false` there only.*
  - *`Bff:PublicOrigin` must be one of the three registered origins. A new origin means changing the realm file and deleting the volume.*
  - *Logout: without `id_token_hint`, Keycloak's end-session endpoint asks "Êtes-vous sûr de vouloir vous déconnecter ?" before it redirects (checked).
    ADR-0006 keeps access and refresh tokens out of the cookie and doesn't mention the ID token. Decide with the owner: keep only the ID token for the hint,
    or accept the confirmation page. Keeping the ID token in the cookie would go beyond ADR-0006's "no tokens in the browser", so it would need a new ADR (`/adr`).*

  *For D3: the ID token's `iss` is `http://localhost:8180/realms/sgc-dev` in development (the port is fixed, so it stays the same) and `sub` is Keycloak's user id (a UUID). It has `email`, `email_verified`, `name` and `preferred_username`.
  `locale` is there only once the user picks a language on Keycloak's pages.*

  *For D4: `roles` holds every realm role of the user, so also `default-roles-sgc-dev`, `offline_access` and `uma_authorization`. Check which claim type
  the OpenID Connect handler gives it (`MapInboundClaims`), and look for `sgc-admin` only.*
- [x] **D2** Host authentication: cookie (`__Host-sgc`, HttpOnly, Secure, SameSite=Lax, sliding 8 h, absolute 12 h) plus OpenID Connect.
  BFF endpoints `GET /bff/login`, `POST /bff/logout`, `GET /bff/user`. `/api/*` returns 401 instead of redirecting. Return URLs are validated as local.
  A configurable `Bff:PublicOrigin` is used for redirect URIs (dev: the Vite origin).

  *From E1: call `app.UseAuthentication()` explicitly, after `UseTenantResolution()`. Without the call, `WebApplication` adds authentication first in the pipeline,
  and D3's upsert in `OnTokenValidated` would run on `/signin-oidc` without a tenant. `HostTests` fails until the call is there.*

  *From C8: the cookie and the OpenID Connect state are protected with the Data Protection keys that `AddIdentityModule` stores in Postgres (ADR-0020).
  `AddAuthentication` calls `AddDataProtection` itself, which is fine: it only adds what's missing. Don't configure Data Protection again
  (application name, key store, key lifetime, `KeyManagementOptions`): `DataProtectionTests` fails on it.*

  *Done 2026-12-08. Owner decision: the session keeps the ID token for sign-out ([ADR-0021](../adr/0021-session-cookie-keeps-the-id-token.md), accepted; it amends ADR-0006).*
  - *The Identity module registers it (`AddIdentityModule` → `AddBffAuthentication`), with its settings checked at startup:
    `IdentityProvider:Authority`, `ClientId` and `ClientSecret`; `Bff:PublicOrigin`, `SessionIdleTimeout` (8 h) and `SessionAbsoluteTimeout` (12 h).
    Startup refuses an authority or a public origin that isn't HTTPS outside Development, a public origin with a path, and an idle time longer than the absolute one.*
  - *The session cookie `__Host-sgc` is `HttpOnly`, `Secure`, `SameSite=Lax`, `Path=/`, without `Domain` or `Expires`: the ticket inside carries the expiry.
    - It slides over 8 hours. ASP.NET Core renews it once half the time has passed, so an idle session ends between 4 and 8 hours after the last request.
    - It ends 12 hours after sign-in however active: the end is stamped in the ticket at sign-in, since a renewal resets `IssuedUtc`.
    - The cookie is the default challenge and forbid scheme, so every request without a session gets 401 (and a forbidden one 403), never a redirect,
      with the `http.unauthorized` problem for JSON clients. Only `GET /bff/login` challenges OpenID Connect.*
  - *OpenID Connect: the authorization code flow with PKCE `S256`, scopes `openid profile email`, no userinfo call, no library telemetry in the requests.
    - **Pushed authorization requests** (RFC 9126) when the provider offers them, which Keycloak does: the Host sends the parameters straight to Keycloak,
      and the browser's URL carries only `client_id` and `request_uri`.
    - Claims keep their JWT names (`MapInboundClaims` off): `sub`, `name`, `email`, `roles`, `sid`. The ones SGC never reads (`typ`, `jti`, `auth_time`, `given_name`,
      `family_name`, `preferred_username`, `email_verified`) are left out of the session: with them, the cookie was 4.1 KB in two chunks; without them, it's 3.3 KB in one.
    - `RequireHttpsMetadata` is off in Development only, for Keycloak over HTTP on localhost.
    - No front-channel logout: `/signout-oidc` is off (`RemoteSignOutPath` empty). The realm doesn't configure it, and a link to it would end the session
      with only the `sid` claim to check.*
  - *ADR-0021: the ticket keeps the ID token and no other token (`SaveTokens` off; `SignInEvents.TokenValidated` stores it).*
  - *Endpoints, in `Features/Bff`:
    - `GET /bff/login?returnUrl=…` sends the browser to Keycloak, then back to the return URL. Only a local path is followed: an absolute URL, `//host`, `/\host`,
      more than 2,048 characters, or any character outside printable ASCII return to `/`. That covers control characters, which browsers drop (`/\t/host`), and the others,
      which Kestrel refuses in `Location`: the redirect after `/signin-oidc` would fail once the user had typed their password.
      A signed-in user goes straight there. It's left out of the OpenAPI document (a navigation, not an API call).
    - `POST /bff/logout` needs `X-CSRF: 1`, through the new `RequireCsrfHeader()`. It deletes the cookie and returns `200 { redirectUrl }`: Keycloak's end-session URL
      with `id_token_hint`, `post_logout_redirect_uri` and `client_id`, or `/` without a session. The SPA navigates there, since `fetch` can't follow a redirect
      to another origin, and a form post couldn't carry the header. Keycloak ends its session without asking and comes back to `/signout-callback-oidc`, which redirects to `/`.
      - It's anonymous, so a browser whose session already ended gets `/` instead of a 401.
      - When Keycloak's metadata can't be read (Keycloak down, and nothing cached since the Host started), it still deletes the cookie, returns `/` and logs a warning:
        a 500 would have dropped the cookie's deletion. A provider without an end-session endpoint gets `/` too, not a relative URL carrying the token.
    - `GET /bff/user` (`RequireAuthorization()`) returns `displayName` and `email` from the claims, with `Cache-Control: no-store`. D3 replaces them with the user's record.*
  - *Redirect URIs are built on `Bff:PublicOrigin` when it's set (G9 sets it to Vite's origin), else on the request's origin, which is what the Host serving the SPA needs.
    A sign-in that fails after Keycloak (an expired attempt, cookies refused) lands on `/` and logs a warning, instead of an error page.*
  - *The Host calls `UseAuthentication()` and `UseAuthorization()` after `UseTenantResolution()`, so `/signin-oidc` already has the tenant (D3).
    The Identity module registers `AddAuthorization()`.*
  - *The AppHost gives the Host `IdentityProvider__Authority` (`http://localhost:8180/realms/sgc-dev`), `__ClientId` and `__ClientSecret` (the D1 parameter).
    It no longer passes `services__keycloak__http__0`.*
  - *Package: `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.15 (MIT, by Microsoft; keep it equal to the runtime). It brings `Microsoft.IdentityModel.*`
    and `System.IdentityModel.Tokens.Jwt` 8.19.2, and `Microsoft.Bcl.Cryptography` 10.0.2 (all MIT, by Microsoft): about 2.3 MB.
    OpenID Connect is one of the hard problems rule 7 keeps packages for.*
  - *Tests:
    - `BffAuthenticationTests`, against a real Keycloak 26.8.2 that imports the D1 realm (`KeycloakFixture`, Testcontainers) and a Host on Kestrel,
      driven by a small cookie-jar browser (`TestBrowser`) that maps the Vite origin to the test Host, as Vite's proxy will:
      sign-in with PAR and the cookie's attributes in one chunk; a ticket with only `id_token`; sign-out without Keycloak's confirmation, and its session over too;
      401 instead of a redirect, on `/api` before the CSRF filter too; local return URLs, signed in and through a whole sign-in (another site's URL, a non-ASCII path);
      sign-out when the provider can't be reached (a second Host on the same database, so the same keys); front-channel logout off;
      the idle limit, and the absolute one between 11 h 58 and 12 h 01, with a test clock.
      `TestBrowser` ignores a `__Host-` cookie, or its renewal or deletion, without `Secure` and `Path=/` or with a `Domain`, as browsers do.
      The cookie's name is checked as written, so a rename without the prefix fails. The dev password is read from the realm file (rule 9).
    - `BffSettingsTests`: the Host refuses to start with each invalid setting, and accepts an HTTP authority in Development only.
    - Mutation testing: each of 16 changes made a test fail (`SaveTokens` on, no stored ID token, `SameSite=None`, a redirect instead of 401, no absolute limit,
      no CSRF on sign-out, no public origin, no `client_id`, the unused claims kept, a backslash return URL, a 9-hour idle time, a non-ASCII return URL accepted,
      the unchecked return URL in the challenge, sign-out failing with the provider down, front-channel logout on, the cookie deleted on another path).
      `HostTests` fails without `UseAuthentication()`, with `UseAuthorization()` before tenant resolution, or with authorization before authentication.*
  - *Checked live under the AppHost, with `curl` through `https://localhost:7180`: anonymous `/bff/user` is a 401 problem; sign-in goes through Keycloak and sets the cookie;
    `/bff/user` returns the admin; sign-out without `X-CSRF` is a 403; with it, Keycloak ends its session without asking, and the browser lands on `/`.
    Through Vite waits for G1 and G9.*
  - *Reviewed by `architecture-reviewer`. Its findings are fixed above, or noted under D3, I2 and the Follow-ups. The main one: ADR-0021 is accepted with this task,
    since the code amends ADR-0006.*

  *For D3:*
  - *Add the upsert to `SignInEvents.TokenValidated`, after the ID token is stored. The issuer is each claim's `Issuer` (`http://localhost:8180/realms/sgc-dev` in development).*
  - *Make `GET /bff/user` return the user's record. Keep the session cookie in one chunk (`BffAuthenticationTests` checks it): two id claims fit in the 700 bytes left.*
  - *ADR-0014 audits sign-out as well as sign-in: `POST /bff/logout` raises `UserSignedOut` through the `User` aggregate, next to `UserSignedIn`.*
  - *Add `UseTenantResolution()` to `BffAuthenticationTests`' Host, before authentication, with the upsert.*
  - *The session's 12-hour end lives in its properties. To reissue the cookie (after the user changes), sign in with the session's own properties:
    `SessionCookieEvents.SigningIn` keeps the end they have. New properties would start another 12 hours.*

  *For D4:*
  - *The role claim type is `roles` (`TokenValidationParameters.RoleClaimType`), so `User.IsInRole("sgc-admin")` works.*
  - *A forbidden request is a 403 with the code `http.forbidden` (the cookie's forbid, then the status code page). For the missing permission's own code,
    write the 403 in an `IAuthorizationMiddlewareResultHandler`.*
- [x] **D3** Identity module:
  - `User` aggregate (tenant, issuer, subject, email, display name, locale, theme, tour completed, status, last sign-in);
  - JIT upsert in `OnTokenValidated`, keyed by (issuer, subject), which adds the `sgc:user_id` and `sgc:tenant_id` claims;
  - publishes `UserSignedIn` (audited);
  - `PATCH /api/v1/me/preferences` (locale, theme, tourCompleted).

  *From C7:
  - Name the user id claim with `SgcClaimTypes.UserId` (`sgc:user_id`, Shared.Infrastructure): telemetry reads it for `user.id` on the request span
    and its logs. Add `SgcClaimTypes.TenantId` there too.
  - In `OnTokenValidated`, first remove any `sgc:*` claim that came from the identity provider. `FindFirst` returns the first match,
    so an `sgc:tenant_id` sent by the provider would be a tenant id taken from outside SGC (ADR-0005).*

  *Done 2026-12-08.*
  - *`User` (Identity `Domain/`) is tenant-owned, in `identity.users`: the first tenant-owned table, with row-level security and a unique index on (tenant, issuer, subject).
    - The email and the display name are copied from the ID token at each sign-in: identity stays in Keycloak (ADR-0006). The display name is `name`, else the email,
      else the subject. An email longer than SMTP allows is dropped, and a name longer than 200 characters is cut.
    - `locale` (`fr`, `ht`, `en`) and `theme` (`light`, `dark`, as in the prototype) are null until the user picks one. `tourCompleted` starts false.
    - The status is `Active` or `Deactivated`. Nothing deactivates a user yet; a deactivated user's sign-in is refused (below), and logged with their id.
    - `UserId` and the events `UserSignedIn` and `UserSignedOut` (the user's id and the time) are in `Identity.Contracts`. `UserSignedIn.FirstSignIn`
      tells the audit log that the sign-in created the account (from the review).
      The supported languages moved to the Kernel (`Locales`), for Tenancy and Identity.*
  - *Sign-in, in `SignInEvents.TokenValidated`, then `Features/SignIn/SignInUser`:
    - removes the provider's `sgc:*` claims, in any case, since `FindFirst` ignores case;
    - finds the user by (issuer, subject) in the request's tenant, or creates them, and saves, which publishes `UserSignedIn` through the outbox;
    - adds `sgc:user_id` and `sgc:tenant_id` (new `SgcClaimTypes.TenantId`) to the session.

    Every user Keycloak signs in is created: invitations are Phase 1 (Follow-ups). A deactivated user lands on `/?error=identity.user.deactivated`,
    without a session or an event. Two first sign-ins of the same user at the same instant: the unique index refuses the second, which lands on `/`,
    and signing in again works.*
  - *The session cookie ends a session without both claims, such as one started before D3, so the code behind an endpoint can count on them.
    With them, the cookie is 3,483 bytes: still one chunk.*
  - *`POST /bff/logout` publishes `UserSignedOut` (ADR-0014, from the D2 review) before it ends the session.*
  - *`GET /bff/user` returns the record: `id`, `displayName`, `email`, `locale`, `theme`, `tourCompleted`. A session whose user isn't in the request's tenant
    gets 404 `identity.user.not_found`.*
  - *`PATCH /api/v1/me/preferences` (`MapApiGroup("me")`, `RequireAuthorization()`) takes `locale`, `theme` and `tourCompleted`, each optional:
    a property left out, or null, keeps its value. It answers 204, or 400 `validation.failed` with `identity.preferences.locale_not_supported`
    or `identity.preferences.theme_not_supported`. The user comes from the session only.*
  - *Until the audit module (F2), nothing handles `UserSignedIn` and `UserSignedOut`: Wolverine finds no route for them and logs it, and they aren't stored.*
  - *Tests:
    - `UserTests` (24, in the new `Sgc.Modules.Identity.Tests`): first and later sign-ins, the display name's fallbacks, emails, preferences, events.
    - Against Keycloak, which the Identity test classes now share (`WithKeycloak` collection), with `BffHost` set up like the real Host
      (tenant resolution, the Tenancy module, messaging):
      - `UserSignInTests`: the first sign-in; the same user found again; one record per user; `sgc:*` claims that Keycloak sends (added through its Admin API)
        never reach the session; both events handled in the tenant; a deactivated user refused; a session without SGC's claims ended;
        another tenant's session finds no user; row-level security on `identity.users` for raw SQL as `sgc_app`.
      - `PreferencesTests`: changes only the session's user, 400, 401, and 403 without `X-CSRF`.
    - Mutation testing: each of 7 changes made a test fail (the provider's claims kept, SGC's claims not added, a session without them accepted,
      a deactivated user signing in, no row-level security, sign-out not recorded, no validator).*

  *For D4:*
  - *`GET /bff/user` and `PATCH /api/v1/me/preferences` have `RequireAuthorization()` only: every signed-in user reads and changes their own record,
    whatever their roles, and the PATCH is a write. CLAUDE.md (rule 2) asks for `RequirePermission` on every endpoint.
    Decided by the project owner (2026-12-08): a permission that every signed-in user holds, such as `identity.me.manage`, on both endpoints.
    No exception to rule 2, so a later build check can require `RequirePermission` on every endpoint.*
  - *In Identity, the user's id is `ClaimsPrincipal.FindUserId()` (`SessionClaims`), never null behind `RequireAuthorization()`. It's internal:
    code outside Identity that needs the id gets a public accessor, not its own parsing of `sgc:user_id`.*
- [x] **D4** Temporary authorization scaffold:
  - `RequirePermission("…")` endpoint extension backed by an `IPermissionResolver`;
  - the Phase 0 implementation maps a Keycloak realm role `sgc-admin` to all permissions, and authenticated users to read permissions;
  - **mark it clearly with a `// PHASE-1: replace with Access module` comment.**

  *From C4: implement `RequirePermission` as authorization metadata (checked by the authorization middleware), not as an endpoint filter.
  The group's validation filter runs before an endpoint's own filters, so an unauthorized caller would get 400 with field codes instead of 403.*

  *From E1: call `app.UseAuthorization()` explicitly, after `UseTenantResolution()` (and after `UseAuthentication()`). `HostTests` checks it, as for D2.*

  *From C6:
  - On `/api`, authorization runs before the group's CSRF filter: no cookie gives 401, and a cookie without `X-CSRF` gives 403 with `csrf.header_missing`,
    as the acceptance below expects. A missing permission is a 403 too, with its own code.
  - Add `/openapi/v1.json` (served outside Production only) and, in Development, `/scalar` to the allow-list with health and the BFF.*

  *Done 2026-12-09.*
  - *`RequirePermission(permission)` (Shared.Infrastructure, `Security/PermissionAuthorization`) works on an endpoint or a group. It adds an authorization policy:
    a signed-in user, plus a `PermissionRequirement` that `IPermissionResolver` decides. The authorization middleware checks it before the endpoint's filters (C4, C6):
    - no session: 401 `http.unauthorized`, even without `X-CSRF`;
    - signed in without the permission: 403 `authorization.permission_missing`, written by an `IAuthorizationMiddlewareResultHandler`, before the CSRF and validation filters,
      and logged (Information) with the permission's name;
    - with it: the API group's filters run as before (403 `csrf.header_missing`, then 400 `validation.failed`).

    Another forbidden request keeps the framework's 403 `http.forbidden`. A permission is lowercase segments separated by dots, two or more
    (`documents.publish` in ADR-0007, `tenancy.branding.manage`); anything else throws when the endpoint is mapped.*
  - *`IPermissionResolver.HasPermissionAsync(user, permission, ct)` runs in the request's scope, so the Access module can read its tables (Phase 1).
    `AddPermissionAuthorization<TResolver>()` registers it with the handler and the 403; `AddIdentityModule` calls it. A second registration throws,
    so the Phase 0 resolver can't stay in force beside the Access module's. The handler decides only the endpoint's coarse check: given a resource
    (ADR-0007's check in a handler), it grants nothing.*
  - *The Phase 0 resolver is Identity's `TemporaryPermissionResolver`, marked `// PHASE-1: replace with Access module` at the class and at its registration:
    - the realm role `sgc-admin` (`User.IsInRole`, on the ID token's `roles`, D1 and D2) holds every permission. Keycloak's default roles grant nothing;
    - every signed-in user holds the read permissions (ending in `.read`) and `identity.me.manage`. The audit module's are left out (from the review):
      ADR-0007 makes `audit.read` the Auditor's own permission, beyond a read-only role, so only `sgc-admin` reads the audit log in Phase 0
      (confirmed by the project owner, 2026-12-09).*
  - *`identity.me.manage` (`IdentityPermissions.ManageOwnAccount`, owner decision under D3) is on `GET /bff/user` and `PATCH /api/v1/me/preferences`,
    which no longer use `RequireAuthorization()`. `/bff/user` documents its 403.*
  - *Tests:
    - `PermissionAuthorizationTests` (22, Shared): 401 then 403 with its code before the handler, on an endpoint and on a group; in an API group, the order
      against `X-CSRF` and validation; another forbid keeps `http.forbidden`; the resolver per request; the policy's metadata; malformed names refused;
      a second resolver refused; nothing granted on a resource.
    - `TemporaryPermissionResolverTests` (23, Identity): the admin role (exactly, and only as a role), the read permissions and the own account for every user,
      not the audit log, nothing else for Keycloak's default roles, nothing without a session.
    - `PermissionTests` (2, against Keycloak): the admin reaches a manage permission that the author doesn't, and the session keeps `sgc-admin` as its role claim.
    - Mutation testing: each of 5 changes made a test fail (no 403 handler, no permission in the policy, the admin role ignored, the own account not granted,
      everything granted to every signed-in user).*
  - *Acceptance: checked with a probe endpoint in the Keycloak tests. `GET /api/v1/tenant/branding` comes with E2, and the Vite origin with G1 and G9.*
  - *Reviewed by `architecture-reviewer`: no blocker. Its findings are fixed above, or noted under F4, G6 and I2.*

  *For E2: `TenancyPermissions` (Tenancy Contracts) with `BrandingRead = "tenancy.branding.read"` and `BrandingManage = "tenancy.branding.manage"`.
  "Any authenticated user" is `RequirePermission(TenancyPermissions.BrandingRead)`: every signed-in user holds read permissions in Phase 0.*

  *For F4: `audit.read` and `audit.verify` (Audit Contracts, `AuditPermissions`) belong to `sgc-admin` only in Phase 0: the resolver leaves the audit module
  out of the read permissions (ADR-0007, Auditor; project owner, 2026-12-09).*
- [x] **D5** Complete `GET /bff/user` with the rest of ADR-0006's summary. Do it after E2, which adds `TenancyPermissions`, and before G4–G6:
  - `permissions`: the names of the catalog's permissions that the user holds in any scope (the endpoint-level check, ADR-0007), sorted.
    The UI uses them to hide what the user can't do; the API still decides;
  - `tenant`: the request's tenant's `displayName` and `accentColor`, through a query interface in `Tenancy.Contracts`, so the shell shows the branding from one call;
  - a minimal permission catalog: each module registers its Contracts' permission names (`AddPermissions(...)`), and a test fails when an endpoint's
    `RequirePermission` names a permission outside it. Phase 1 adds the localized labels (ADR-0007).

  *Scheduled by the project owner on 2026-12-09. ADR-0006 lists the current user, tenant, locale and permissions summary in `GET /bff/user`;
  D2–D4 added the user and the locale only, and G6 needs the permissions ("read-only without permission").
  `IPermissionResolver` answers for one permission at a time, so the summary asks it for each name in the catalog: `sgc-admin`'s "every permission"
  is the whole catalog. The list is computed on each request and never stored in the session cookie, which stays in one chunk.*

  *Done 2026-12-09.*
  - *`GET /bff/user` adds two properties to the user's record. Both are worked out on each request and never kept in the session cookie:
    - `tenant`: the request's tenant's `displayName` and `accentColor` (`CurrentTenantResponse`), from Tenancy's new `ITenancyQueries.GetBrandingAsync(ct)`;
    - `permissions`: the catalog's names that `IPermissionResolver` grants the user, in ordinal order. In Phase 0, `sgc-admin` gets the whole catalog,
      and any other user `identity.me.manage` and `tenancy.branding.read`.

    A session whose user has no record in the tenant still gets 404 `identity.user.not_found`, before either is read.*
  - *`ITenancyQueries` (`Tenancy.Contracts/Queries`, registered scoped by `AddTenancyModule`) reads the tenant from `ITenantContext` and takes no tenant id:
    `tenancy.tenants` is global, without row-level security, so a query by id could read any tenant's branding. Without a tenant, it throws.
    `TenantBranding` moved from `Tenancy.Contracts/Events` to the Contracts' root, since the query returns it too. The event's JSON doesn't change.
    Identity now references `Tenancy.Contracts` (ADR-0002).*
  - *The catalog (`PermissionCatalog`, Shared.Infrastructure `Security`) holds the names that each module registers in `Add<Name>Module`
    with `services.AddPermissions(...)`: Identity's `identity.me.manage`, and Tenancy's `tenancy.branding.read` and `tenancy.branding.manage`.
    A malformed name throws, and so does a name registered twice. It holds names only: the localized labels come with the Access module (Phase 1, ADR-0007).*
  - *The Host's build refuses an endpoint whose `RequirePermission` names a permission outside the catalog, and names the endpoint and the permission.
    It's a fourth rule in `TryWriteApiDocumentAsync` (C6), so a misspelled constant, or a module that forgot `AddPermissions`, fails the build.*
  - *Tests:
    - `PermissionCatalogTests` (Shared): every module's names in ordinal order, exact matches, an empty catalog, malformed and duplicate names refused,
      and the endpoints whose permission is outside the catalog, on an endpoint or a group. `ApiConventionsTests` runs the build's check with one.
    - `TenancyQueriesTests` (on `ApiHost`): each tenant's own branding as it is now, and a scope without a tenant refused.
    - `CurrentUserTests` (against Keycloak): the admin's and the author's permissions in order, none of them in the session; the tenant's branding,
      changed in the database during the session; each tenant's own branding, on two Hosts sharing a database.
    - Mutation testing: each of 6 changes made a test or the build fail (the resolver ignored, the catalog unsorted, the query ignoring the tenant,
      no catalog rule in the build, a duplicate accepted, and Identity's permission not registered, for which the Host's build names both of its endpoints).*
  - *Reviewed by `architecture-reviewer`: no blocker. Its nits are fixed: Identity registers its permission outside the `PHASE-1` block,
    which only the resolver belongs to; the one-call-per-permission summary is a Phase 1 follow-up.*

**Acceptance:** sign-in and sign-out work through the Vite dev origin. `GET /api/v1/tenant/branding` without a cookie gives 401, and without `X-CSRF` gives 400 or 403.

### E. Tenancy module

- [x] **E1** `Tenant` (global table `tenancy.tenants`): slug, display name, accent color, default locale, enabled locales, status.
  `Tenancy:Mode=Single`, `Tenancy:DefaultTenantSlug=demo`. The migration service seeds the `demo` tenant in Development.

  *From H2:
  - Register the `TenancyDbContext` and the `demo` seeder in `AddTenancyPersistence`, the seeder with `AddDevelopmentSeeder<T>()` (an `internal sealed` `IDevelopmentSeeder`).
  - It runs after every migration, as `sgc_migrator` without a tenant, on every start of the migration service: add the tenant only when it's missing,
    through `TenancyDbContext`.
  - The migration service has no messaging, so creating the tenant must raise no integration event. Saving one would throw.
  - The migration service doesn't get the Host's `Tenancy:*` settings. Read the slug the seeder uses and the one the Host resolves from one place,
    so that they can't drift.*

  *From C3:*
  - *`Tenant` is configured with `IsGlobal()`;*
  - *keep the health endpoints (C7) out of tenant resolution, so liveness doesn't depend on the tenant directory;*
  - *turn on `ValidateScopes` and `ValidateOnBuild` in every environment, so a singleton that captures the scoped `TenantContext` fails at startup.*

  *Done 2026-12-07.*
  - *`Tenant` is an `AggregateRoot` keyed by Kernel's `TenantId`. Its values come from code or, from E2 on, from a validated request,
    so `Create` throws on a bad one. The rules:
    - the slug is a DNS label (1–63 lowercase letters, digits and hyphens), since it becomes the SaaS subdomain, and it never changes;
    - the display name has 2–80 characters once trimmed;
    - the accent color is `#rrggbb`, stored lowercase;
    - the enabled locales are distinct values among `fr`, `ht` and `en`, and include the default locale.*
  - *Status is `Active` or `Suspended`, stored by name. Only an active tenant resolves: a suspended one gets the unknown tenant's 404.
    Nothing suspends a tenant yet. That transition comes with its use case, audited as a lifecycle action (ADR-0014).*
  - *`tenancy.tenants` (migration `Initial`) is global: no `tenant_id`, no row-level security. `slug` is unique, `enabled_locales` is `text[]`.*
  - *`TenantDirectory` implements `ITenantDirectory` with one indexed query per request, without a cache. `AddTenancyModule` registers it together with `AddTenantResolution`.
    The Host calls `UseTenantResolution()` after `UseErrorHandling()`. `HostTests` checks that order, and two more rules:
    a `UseRouting()` call, if one is ever added, goes before it; once any SGC assembly registers authentication or authorization,
    the Host calls `UseAuthentication()` and `UseAuthorization()` explicitly, after it (D2, D4).*
  - *The slug has one source: the AppHost gives `Tenancy__DefaultTenantSlug=demo` to both the migration service and the Host. The Host's `appsettings.json` sets `Tenancy:Mode=Single`.
    `DemoTenantSeeder` reads the same setting, and fails without it. It adds `Organisation démo` (`#1d4ed8`, `fr`, all three locales) only when no tenant has the slug,
    so changes made later stay. It raises no event.*
  - *`/health/live` short-circuits (`ShortCircuit()` in `MapDefaultEndpoints`): it answers where routing runs, which is first in the pipeline, before tenant resolution.*
  - *`AddServiceDefaults` turns on `ValidateScopes` and `ValidateOnBuild` in both processes, in every environment.
    A singleton that a factory delegate builds is only checked when it's first resolved.*
  - *Tests:
    - domain unit tests in the new `Sgc.Modules.Tenancy.Tests`;
    - integration tests with the real roles: the migration, the seeder (adds the tenant once, keeps later changes, fails without the slug),
      the directory as `sgc_app`, and the request pipeline;
    - Shared tests: the scope validation in Production, and `/health/live` answering before tenant resolution.*
  - *On a fresh database, EF Core logs a failed `SELECT` on the module's `__ef_migrations_history` (a `fail` line, event 20102) before it creates that table.
    The migration then applies. It's harmless and stops once the table exists.*

  *For E2:*
  - *add the branding change to `Tenant`, with the same display name and accent color checks. The request validator returns the codes and checks the WCAG contrast;*
  - *the validator checks the display name's length once trimmed, as `Tenant` does. Otherwise `" A "` passes validation and throws in the domain (a 500);*
  - *`tenancy.tenants` is global: no query filter and no row-level security, and default privileges let `sgc_app` update any row.
    Load the tenant to change only by `ITenantContext.TenantId`, never by an id from the route or the body,
    and add an integration test with two tenants showing that a `PUT` changes only the resolved tenant's row.
    A write-only policy (`id` matching `app.tenant_id`, reads left open for the directory) would add a database layer, but ADR-0005 says global tables have none: that needs an ADR;*
  - *decide whether two administrators saving at once needs `HasXminConcurrencyToken()` on `Tenant`;*
  - *map the endpoints with `endpoints.MapApiGroup("tenant")` (C6).*
- [x] **E2** `GET /api/v1/tenant/branding` (any authenticated user) and `PUT /api/v1/tenant/branding` (permission `tenancy.branding.manage`).
  Validation: display name 2–80 characters. Accent color is a hex value with **WCAG contrast ≥ 4.5:1 against white or near-black text**; return a helpful error otherwise.

  *Done 2026-12-09.*
  - *`TenancyPermissions` (Tenancy Contracts): `tenancy.branding.read` and `tenancy.branding.manage`.*
  - *`GET /api/v1/tenant/branding` (`tenancy.branding.read`: every signed-in user in Phase 0) returns `{ displayName, accentColor }`.
    `PUT` (`tenancy.branding.manage`: `sgc-admin` only) takes both values, replaces the branding and returns 200 with the stored values (the name trimmed,
    the color lowercase), so the SPA doesn't need to read it again. Both load the tenant by `ITenantContext.TenantId` and nothing else.
    They're in `Features/Branding`, mapped with `MapApiGroup("tenant")`.*
  - *Validation (`UpdateBrandingRequestValidator`), one code per field:
    - `displayName`: `validation.required`, then `validation.length` (2–80 once trimmed), then `validation.format` for a control character
      (Unicode Cc: NUL, tab, line breaks, DEL, C1) inside the name. Postgres can't store a NUL, which was a 500 (from the review); a line break around the name is trimmed;
    - `accentColor`: `validation.required`, then `validation.format` (`#rrggbb`, either case), then `tenancy.branding.accent_color_low_contrast`.*
  - *The contrast rule, as written in the task (project owner, 2026-12-09): white **or** near-black text on the accent reaches 4.5:1.
    `AccentColorRule` (Domain) computes WCAG 2.2's relative luminance and contrast ratio in a few lines, with no package. Near-black is `#0f172a`,
    the web app's `--text` in the light theme. The rule refuses only mid-tones: `#777777` gets 4.48 with white text and 3.99 with near-black,
    while `#f59e0b` passes with near-black text (8.31). So the text on the accent isn't always white (G7).*
  - *`Tenant.ChangeBranding` checks the rules of `Create`, which now include the contrast and no control character in the name, and throws on a bad value:
    the validator answers first. Values equal to the current ones change nothing.*
  - *`RequirePermission` accepts `tenancy.branding.manage` in any scope. The branding is tenant-wide, so the PUT has a `PHASE-1` marker (Follow-ups).*
  - *Concurrency (project owner, 2026-12-09): `Tenant` has `HasXminConcurrencyToken()` (migration `TenantConcurrencyToken`, which has no SQL).
    A save overtaken by another between its read and its write gets 409 `tenancy.branding.concurrent_change` and saves nothing. That keeps E3's `before` true.
    It doesn't stop an administrator from overwriting a change made while their form was open (Follow-ups, `If-Match`).*
  - *Tests:
    - unit, in `Sgc.Modules.Tenancy.Tests`: `AccentColorRuleTests` (WCAG's values, and colors just above and below 4.5 on each side), `ChangeBranding` in `TenantTests`,
      and `UpdateBrandingRequestValidatorTests`;
    - integration, `BrandingTests` on the new `ApiHost`: the Host's pipeline and the Phase 0 resolver, with a test authentication handler instead of Keycloak (ADR-0006).
      GET by a reader; PUT by an administrator, stored trimmed and lowercase; 403 `authorization.permission_missing` for a reader; 401 without a session,
      even without `X-CSRF`; 403 `csrf.header_missing`; 400 with a code per field, a NUL included; with two tenants on one database, each Host reads
      and changes only its own tenant; 409 when another save lands between the read and the write.
    - Mutation testing: each of 6 changes made a test fail (no `xmin` token, the read permission on PUT, another tenant's row loaded by the PUT or by the GET,
      the name's length counted untrimmed, no 409 mapping).*
  - *Reviewed by `architecture-reviewer`: no blocker. Its findings are fixed above, or noted in the Follow-ups (Tenant scope, `tenancy.branding.read` for everyone).*
  - *Acceptance of D: `GET /api/v1/tenant/branding` without a session is a 401, and signed in without `X-CSRF` a 403 (`BrandingTests`). Through the Vite origin waits for G1 and G9.*

  *For E3:*
  - *Raise `TenantBrandingChanged(TenantId, Before, After, ChangedBy, OccurredAt)` in `ChangeBranding`, only when a value changes (it already returns early otherwise),
    with `TenantBranding(DisplayName, AccentColor)` for before and after, and the time from `TimeProvider`.*
  - *`ChangedBy` is the session's `UserId`, since F2's `IAuditFact` has an actor. `Tenancy.Contracts` references `Identity.Contracts` for the type,
    and Identity adds the public accessor of the session's user id that D3's note asks for: Tenancy doesn't read `sgc:user_id` itself.*
  - *The event concerns the request's own tenant, which the outbox stamps on it, so the follow-up on events of global aggregates doesn't block it
    (project owner, 2026-12-09; narrowed in Follow-ups). The payload's `TenantId` names the tenant too.*
  - *`ApiHost` already registers messaging. Test that the event is stored with the change in the request's tenant, and that unchanged values raise none.*
- [x] **E3** Publish `TenantBrandingChanged { before, after }` (audited).

  *Done 2026-12-09.*
  - *`TenantBrandingChanged(TenantId, Before, After, ChangedBy, OccurredAt)` and `TenantBranding(DisplayName, AccentColor)` are in `Tenancy.Contracts/Events`
    (D5 moved `TenantBranding` to the Contracts' root). `Tenancy.Contracts` references `Identity.Contracts` for `UserId`.*
  - *`Tenant.ChangeBranding(displayName, accentColor, changedBy, changedAt)` raises it only when a value changes, with the branding before and after.
    Saving publishes it through the outbox in the same transaction (ADR-0010): an overtaken save (409) publishes nothing, and a 403 or a 400 never reaches the domain.*
  - *The actor: Identity's new `IIdentityQueries` (`Identity.Contracts/Queries`, registered scoped by `AddIdentityModule`) has `FindUserId(ClaimsPrincipal)`,
    the public accessor of the session's user id that D3 asked for. The PUT takes the user from it and the time from `TimeProvider`.
    A query interface keeps `Identity.Contracts` on the Kernel alone: a static accessor would have needed `SgcClaimTypes` (Shared.Infrastructure) there.*
  - *The tenant: the event is about the request's own tenant, which the outbox stamps on it, and its `TenantId` names it too (project owner, 2026-12-09).*
  - *Until the audit module (F2), nothing handles it: Wolverine finds no route and logs it, as for `UserSignedIn`, and the event isn't stored.
    So branding changes made before F2 ships are never audited: don't release between E3 and F2.*
  - *From the review: Wolverine's serializer read strongly-typed ids back empty, for every event since C5. Fixed in its own commit (C5's note).*
  - *Tests:
    - unit, in `TenantTests`: the event with its before, after, user and time; one per change, each with its own before; none for the current values
      (trimmed and lowercased) or a refused value; none from `Create`;
    - integration, `TenantBrandingChangedTests` on `ApiHost` with a recording handler (`RecordEvents`): the PUT's event, handled in the request's tenant,
      with the time from the Host's `TimeProvider` (a test clock three days ahead); with two tenants on one database, the `acme` Host's event in `acme`;
      nothing for the current values; nothing for a 409, a 403 or a 400. The two test Hosts now share one recorder (`RecordedEvents`).
    - Mutation testing: each of 4 changes made a test fail (no event, an event for unchanged values, another user as `ChangedBy`, `before` taken after the change).*

### F. Audit module ([ADR-0014](../adr/0014-tamper-evident-audit-log.md), [ADR-0022](../adr/0022-audit-facts-are-integration-events.md))

*Order (project owner, 2026-12-09): F1, then F2a, F3 and F2b, then F4. F2 was split in two, and F3 comes before F2b because the appender hashes with it.*

- [x] **F1** `audit.entries` per the ADR:
  - unique `(tenant_id, seq)`, RLS enabled;
  - app role has `INSERT, SELECT` only, and a trigger blocks `UPDATE`/`DELETE`.

  *From H1: default privileges give `sgc_app` `SELECT, INSERT, UPDATE, DELETE` on every new table, so the migration that creates
  `audit.entries` must `REVOKE UPDATE, DELETE ON audit.entries FROM sgc_app`. Nothing grants them back later (`DatabaseRolesTests` checks it).
  The other integration tests create their tables as the superuser and grant `ON ALL TABLES` to `sgc_app`, which would hide a missing revoke:
  test F1 with the migration applied as `sgc_migrator` after the default privileges, as `RolesDatabase` does.
  The append (F2) and the retention purge (ADR-0014) must not become `SECURITY DEFINER` functions (see `backend.md`).*

  *Done in the Audit module's `Initial` migration (`AuditDbContext`, `AuditEntry`):*
  - *The ADR's columns, with the types it leaves open:
    - `id` (`AuditEntryId`), `actor_user_id` and `on_behalf_of_user_id` (`UserId?`, null for the system itself) are `uuid`;
    - `subject_id` is text of up to 100 characters, not `uuid`: an entry's canonical form is hashed for good, so the type can't change later,
      and a subject may not be an aggregate, such as a role name or a setting key (project owner, 2026-12-09);
    - `data` is `jsonb` (`{}` when there are no details), `ip` is `inet`, `prev_hash` and `hash` are `bytea`;
    - CHECKs: `seq > 0`, `data` is a JSON object, and both hashes are 32 bytes.*
  - *Append-only in two layers:
    - `REVOKE UPDATE, DELETE` leaves `sgc_app` with `SELECT, INSERT` (default privileges never grant `TRUNCATE`). Postgres checks rights before it fires triggers,
      so this is what stops the Host (`42501`);
    - `audit.reject_entry_change()` (plpgsql, not `SECURITY DEFINER`) raises `restrict_violation` from a row trigger on `UPDATE`/`DELETE`,
      and from a statement trigger on `TRUNCATE`, which a row trigger doesn't see (project owner, 2026-12-09). They stop the owner, `sgc_migrator`.
      The retention purge disables the row trigger only (Follow-ups).*
  - *For F2. An entry can't be fixed after the insert, so the appender hashes exactly what Postgres stores, and stores only what it accepts:
    - `AuditEntry` has only EF Core's constructor: the appender adds its factory.
    - No idempotency column. Whichever key F2 picks (an `EventId` on the events, or the envelope id), it can be the entry's `id`.
      The primary key refuses a second append with a 23505 that aborts the transaction, so the appender looks for the id under the advisory lock first,
      and a redelivered fact then changes nothing instead of going through its retries to the dead letters.
      An envelope id as the entry's id must be a UUIDv7 (ADR-0014): check how the Host's Wolverine generates them.
    - `occurred_at` and `recorded_at` have no database default, since both are hashed: the appender sets them (`TimeProvider` for `recorded_at`).
      `timestamptz` keeps whole microseconds, and a `DateTimeOffset` has 100 ns ticks: the appender truncates both to the microsecond before hashing.
    - Postgres refuses a string longer than its column (22001), and a NUL character in text or `jsonb`. Either would fail every retry
      and leave a gap in the log. Correction from F3: it doesn't refuse an overlong string whose excess is spaces, it cuts it silently,
      which would leave an entry that never matches its hash, so `AuditEntry.Chain` refuses any string longer than its column. Before hashing, the appender cuts each string to its `AuditEntry.*MaxLength`, removes NUL characters,
      and drops an IPv6 zone id, which `inet` doesn't store.
    - `seq` has no sequence: the appender numbers a tenant's entries from 1 under the advisory lock.*
  - *For F3: `jsonb` keeps neither the keys' order nor the spacing, so the hash covers a canonical form computed from the values, never from the JSON text:
    the appender's values before the insert, and verify's as read back. The canonical timestamp has microsecond precision,
    and a golden file has an instant finer than a microsecond.*
  - *Tests: `AuditEntriesTableTests` on `RolesDatabase`, migrated by `DatabaseMigration.RunAsync` as `sgc_migrator`:
    - `sgc_app` holds exactly `SELECT, INSERT` (column rights included), also after a second run of the migration service. Its `UPDATE`, `DELETE` and `TRUNCATE` get `42501`;
    - the owner's `UPDATE`, `DELETE` and `TRUNCATE` get `restrict_violation`, and the entry is unchanged;
    - row-level security is forced with `tenant_isolation` as the only policy: each tenant sees its own entry, none without a tenant, and can't insert one for another tenant;
    - `(tenant_id, seq)` is unique within a tenant, and the four CHECKs refuse a malformed entry (`data` an array or JSON `null` included);
    - the model matches the migration (`HasPendingModelChanges`), and an entry inserted in SQL reads back through `AuditDbContext`.
    - No unit test project yet: F1 has no domain logic, and Microsoft Testing Platform fails a project that runs no tests. F3 creates it with the golden files.
    - Mutation testing: each of 5 changes made a test fail (no `REVOKE`, no row trigger, no statement trigger, no `EnableTenantRls`, no `data` CHECK).*
  - *Reviewed by `architecture-reviewer`: no blocker. Its findings are fixed above (the `data` CHECK, the purge's trigger) or noted for F2 and F3.*
- [x] **F2a** The request's origin through the outbox ([ADR-0022](../adr/0022-audit-facts-are-integration-events.md)):
  - Shared.Infrastructure records each request's client IP address and `User-Agent` header in a scoped `IRequestOrigin`;
  - the outbox writes them as headers of each envelope it stores, and the message middleware restores them on the handler's scope,
    with the envelope's correlation id (the request's trace id);
  - modules read `IRequestOrigin`, never envelope headers.

  Tests: an event saved during a request reaches its handler with the request's origin, and one saved outside a request has none.
  An event raised by a handler keeps the origin of the first request, and so does a message read back from the database.

  *Done in Shared.Infrastructure:*
  - *`IRequestOrigin` (`Http`) has one implementation, the scoped `RequestOrigin` (architecture test). `AddTenantContext` registers it with `TenantContext`.
    `TenantResolutionMiddleware` records it before it looks the tenant up, so a refused request has one too:
    - the address is `Connection.RemoteIpAddress`. An IPv4 client of a dual-stack socket is given as IPv4, and an IPv6 address loses its zone, which `inet` doesn't store;
    - the user agent is cut to 512 characters (`RequestOrigin.UserAgentMaxLength`, the length of `audit.entries.user_agent`), never inside a surrogate pair;
    - the correlation id is the trace id of the request's span (`IHttpActivityFeature`). ASP.NET Core starts that span whenever logging or tracing is on,
      which they always are in the Host.*
  - *The outbox reads the origin of the scope that saves, from the context's `ApplicationServiceProvider` as it already did for `IWolverineRuntime`.
    It publishes each event with the headers `sgc-ip` and `sgc-user-agent`, for the values it has, and with the trace id as the envelope's correlation id.
    Wolverine would take the correlation id from the current span, and makes up a GUID without one. Written from the origin, a chain keeps the request's id
    even where no span is recorded.*
  - *`MessageOriginMiddleware` restores them before each SGC handler, after `MessageTenantMiddleware`, with the same normalization.
    - It restores any envelope's correlation id, so the handler of a job's event gets the job's trace id, without an address or a user agent.
    - A header that isn't an IP address can only come from something other than the outbox. The handler runs without an address, and a warning logs the envelope id only.
      Unlike a bad tenant, it doesn't send an audit fact to the dead letters.*
  - *Modules can't use the middleware (`ModuleBoundaryTests`). `backend.md` (Messaging) has the rules.*
  - *Request spans no longer carry the user agent. The OpenTelemetry ASP.NET Core instrumentation (C7) tagged each one with `user_agent.original`,
    which the traces kept outside the audit log's retention. `ServiceDefaults` now removes the tag (`ServiceDefaultsTests`).*
  - *For F2b and later:
    - the appender reads `IRequestOrigin`. F1's notes still apply to the user agent, which can hold any character a client sends;
    - a client chooses the trace id through `traceparent`, so the correlation id is a key into the traces and logs, never evidence;
    - an error response's `traceId` is the whole W3C id (`00-<trace id>-<span id>-01`), which contains the correlation id. A search by correlation id accepts both.*
  - *Tests:
    - unit (`RequestOriginTests`, `MessageOriginMiddlewareTests`, `TenantResolutionTests`): capture, normalization, missing values, a span that isn't W3C,
      the restore, an address header that isn't one (logged without its value), and the origin of a request refused for an unknown tenant;
    - integration (`OutboxTests`, where no span is recorded):
      - an event saved with an origin reaches its handler with it, and so does the event that handler raises. Both envelopes carry the headers and the correlation id;
      - an event saved without one, on a host that just handled one saved with an origin, has no `sgc-*` header, and its handler gets no address or user agent;
      - a handler fails three times, so the scheduled retry 10 s later reads the message back from its row. It gets another object, equal to the one published,
        and every attempt sees the origin;
    - end to end (`TenantBrandingChangedTests`): `PUT /api/v1/tenant/branding` with a `User-Agent` and a `traceparent` reaches the handler
      with 127.0.0.1, that user agent and that trace id. `RecordedEvents` now records the origin each handler saw;
    - sign-in and sign-out (`UserSignInTests`): `UserSignedIn` and `UserSignedOut` reach their handlers with the origin of the OIDC callback and of `POST /bff/logout`.
      `TestBrowser` now sends a `User-Agent`, as a browser does;
    - Mutation testing: without the correlation id in the outbox, two integration tests fail on Wolverine's made-up GUID.*
  - *Reviewed by `architecture-reviewer`: no blocker. Fixed from its findings: the user agent in request spans, the sign-in origins,
    and the save without an origin after one with an origin, whose correlation id must be present. Left as they are: the name `AddTenantContext`,
    whose summary says it registers the origin too, and the two middlewares' shared predicate, which is `MessageTenantMiddleware.AppliesTo`.*
- [x] **F2b** `Audit.Contracts`: an `IAuditFact` shape (action, subject, data, actor, on-behalf-of, occurredAt). The handler appends with a per-tenant advisory lock and the hash chain.
  - [x] First, in its own pull request: `UserId` moves from `Identity.Contracts` to `Sgc.Shared.Kernel`, a namespace change only (ADR-0022).

    *Done. `Tenancy.Contracts` and the Audit module no longer reference `Identity.Contracts`, which they used only for `UserId`. The Tenancy module,
    which reached `IIdentityQueries` through `Tenancy.Contracts`, now references it itself. `backend.md`'s Contracts rule follows ADR-0022.*

  *Decided in ADR-0022 (project owner, 2026-12-09), which answers the questions in the notes below:
  - the events implement `IAuditFact` with explicit members, and the Audit module's `AuditFactHandler` has one `HandleAsync` per audited event,
    which an architecture test checks;
  - idempotency: each fact carries a `FactId` (UUIDv7), which becomes the entry's `id`. The appender looks for it under the advisory lock first;
  - a fact whose `ConcernedTenant` isn't the handler's tenant goes to the dead letters without retries;
  - the IP address, user agent and correlation id come from `IRequestOrigin` (F2a), and the actor's display name from `IIdentityQueries`;
  - actions: `identity.user.signed_in` (data `firstSignIn`), `identity.user.signed_out`, and `tenancy.branding.changed` (data `before` and `after`).*

  *From C5:
  - Audit facts that are integration events implement `IIntegrationEvent`, and the aggregate raises them.
  - The Audit handler is a public static adapter (ADR-0019) that resolves an internal appender.
  - Delivery is at-least-once, so the appender must not chain the same fact twice. Key it on the fact's id or the envelope id.*

  *From E3:
  - `TenantBrandingChanged` (`Tenancy.Contracts/Events`): action `tenancy.branding.changed`, say, subject the tenant (`TenantId`),
    data `Before` and `After` (`TenantBranding`: `DisplayName`, `AccentColor`), actor `ChangedBy`, time `OccurredAt`. It's handled in the tenant it's about.
    The actor's display name can come from a new member of Identity's `IIdentityQueries`.
  - Idempotency: the events have no id of their own, and a module can't read Wolverine's envelope id (no Wolverine types in modules, ADR-0019).
    Decide between an `EventId` on the events (an addition, so allowed) and a Shared accessor of the envelope id.
  - Check that `TenantBrandingChanged.TenantId` equals the handler's tenant, and dead-letter it otherwise: the first event about another tenant
    (Phase 5's control plane, Follow-ups) then can't land in the wrong tenant's chain.
  - The request's IP, user agent and correlation id (D3's note below) apply to this event too.*

  *From D3:
  - `UserSignedIn` (with `FirstSignIn`, true when the sign-in created the account) and `UserSignedOut` (`Identity.Contracts`) carry the user's id and the time.
    The handler can read the actor's display name through a query, but not the request's IP, user agent or correlation id: it runs outside the request.
    Decide how they travel with the event through the outbox before writing the handler (`/adr`).
  - Until then nothing handles these events (Wolverine logs "no route"), and they aren't stored.*

  *Done in `Audit.Contracts`, the three events, the Audit module (`Features/AppendFact`) and Shared.Infrastructure:*
  - *`IAuditFact` and `AuditSubject` are as ADR-0022 has them. The events implement them with explicit members, so their JSON gains only `factId`:
    - `UserSignedIn`: `identity.user.signed_in`, data `firstSignIn`;
    - `UserSignedOut`: `identity.user.signed_out`, no data;
    - `TenantBrandingChanged`: `tenancy.branding.changed`, data `before` and `after`, about the tenant under its new name, `ConcernedTenant` the tenant.

    A sign-in's subject is the user, by id only: the actor's name is already in `actor_display` (project owner, 2026-12-09).*
  - *`AuditFactHandler` has one line per event. `AppendAuditFact` appends the fact:
    1. it reads the fact's members once. It refuses a fact without a `FactId`, one whose members throw (an event read back without a property),
       one handled without a tenant, and one handled in another tenant than its `ConcernedTenant`;
    2. it writes the data (`AuditData`): camelCase names, ids as UUID strings, enums as camelCase names, and `null` as `{}`.
       `long`, `ulong`, `decimal`, `Int128`, `UInt128` and `BigInteger` are written as strings, by type, keys included. NUL characters are removed,
       and anything but an object is refused;
    3. it reads the actor's display name through `IIdentityQueries.FindDisplayNameAsync` (new), in the scope's tenant;
    4. in one transaction, explicitly READ COMMITTED, it takes `pg_advisory_xact_lock(hashtextextended('audit:' || tenant_id, 0))` and looks for the `FactId`,
       so a fact delivered again changes nothing. REPEATABLE READ would take its snapshot before the lock is granted, and number two entries the same.
       A `FactId` found with another action or time logs an error: an event copied with `with` keeps its `FactId`, and `backend.md` forbids that;
    5. it reads the tenant's last link and calls `AuditEntry.Chain`, with the origin from `IRequestOrigin` and `recorded_at` from `TimeProvider`.
       Display names, the user agent and the correlation id are cut to their column (never inside a surrogate pair) and lose their NUL characters.
       The action and the subject's type and id, keys the code defines, are refused instead, since cut they would name something else.*
  - *A fact it can never append throws `UnprocessableMessageException` (Shared.Infrastructure, `Messaging`, public), which Wolverine sends to the dead letters
    at once, without retries. `InvalidMessageTenantException` now derives from it. The error log and the exception message carry the fact's id, its action and
    the reason (with the type of the exception it comes from), never an inner exception, whose message could quote the data.
    `Chain` now also refuses a NUL character, which Postgres would refuse at the insert, and an empty actor or on-behalf-of id: such a row could be stored
    but never read back, and verify would report it as a broken link for good (ADR-0023).*
  - *`StronglyTypedIdJsonConverter` is public, for `AuditData`. `Identity.Contracts` and `Tenancy.Contracts` reference `Audit.Contracts`, and the Audit module
    references their Contracts. `backend.md` has the rules in its new "Audit facts" section.*
  - *Test hosts: `ApiHost` adds Identity's persistence and `IdentityQueries`, and `BffHost` the Audit module, so both append real entries.
    The recording handlers (`RecordEvents`) run beside the audit module's, each on its own queue.
    `RolesDatabase`'s test databases now have pooling off, as `PostgresFixture`'s do: each host's idle pool outlived it, and a run reached `max_connections`.
    `TenantIsolationTests` now has one test on a pooled connection instead.*
  - *Tests:
    - unit:
      - what each event says (`UserEventsTests`, `TenantBrandingChangedTests`): action, subject, data as JSON, actor, tenant, and a distinct UUIDv7 `FactId`;
      - `AuditDataTests`: names, ids, enums, wide numbers by type and as keys, smaller numbers left as numbers, NUL removed, non-objects and NaN refused;
      - `Fit` removes NUL and cuts without splitting a surrogate pair. `Chain` refuses NUL and an empty actor. The domain tests compare events apart from their `FactId`;
    - integration (`AuditFactTests`):
      - a branding change end to end, with every column checked (the actor's name, the origin with the client's trace id, `recorded_at` from the Host's clock),
        and the chain verifies;
      - the actor's name, and none for an unknown user or the system;
      - a fact delivered twice is appended once without an error, and four deliveries at once give one entry;
      - a copy made with `with` isn't appended, and the error log names its `FactId`;
      - 24 appends at once across two tenants are numbered 1 to 12 in each, and both chains verify;
      - ten refusals append nothing, and no exception carries an inner exception or the data;
      - a name, a user agent and the data are cut and cleaned through Postgres, and the chain verifies;
      - a save that fails once is retried in a new scope and appended once;
      - a fact about another tenant goes to the dead letters after one attempt, with no entry in either chain;
    - integration elsewhere:
      - `IdentityQueriesTests`: the name in its tenant only;
      - `OutboxTests`: `UnprocessableMessageException` means one attempt, then one dead letter;
      - `UserSignInTests`: the entries of a sign-in, a sign-out and a sign-in, by the user, with each request's origin;
      - `TenantIsolationTests`: one pooled connection serves tenant A, tenant B, no tenant and A again, and each sees only its own rows;
    - architecture: `AuditFactHandler` handles every `IAuditFact` and nothing else, an event's JSON has its `factId` and none of its description,
      and Contracts use only the Kernel and other Contracts, `Audit.Contracts` only the Kernel;
    - Mutation testing: each of 11 changes made a test fail:
      - no lock (a duplicate `seq`), no redelivery check, no `ConcernedTenant` check;
      - `long` or `decimal` written as numbers, no NUL removal in the data, and none in `Fit`;
      - no empty-actor check (unit and integration), a member read outside the refusal's guard, no error on a reused `FactId`;
      - a subject id cut instead of refused.

      One survived: the connection interceptor setting nothing without a tenant. Npgsql resets a pooled connection's settings before it reuses it,
      so the pooled test still sees no rows: two protections, of which the test pins the result.*
  - *Reviewed by `architecture-reviewer`: one blocker, fixed (an empty actor id, which would have stored an unreadable row). Also fixed from its findings:
    - the copy made with `with`;
    - subject keys that were cut;
    - members read outside the refusal's guard;
    - inner exceptions in refusals;
    - the explicit isolation level;
    - the missing tests (concurrent redelivery, cuts through Postgres, a retry after a failed save);
    - a pooled-connection test;
    - the Contracts rule;
    - `backend.md`'s wording.

    Left as it is: a refusal is logged twice, by the appender and by Wolverine. The appender's line is the one to alert on (Follow-ups).*
- [x] **F3** RFC 8785-style canonical JSON plus SHA-256 chaining, with **golden-file tests**. `GET /api/v1/audit/verify` (`audit.verify`) reports the first broken link.

  *It comes before F2b, which hashes with it, so its tests build their chains without the appender.*

  *Done in the Audit module (`Domain/CanonicalJson`, `AuditEntry.Chain`, `AuditChain`, `Features/VerifyChain`):*
  - *The hash (ADR-0014) is `SHA-256(prev_hash ‖ canonical form)`, and a tenant's first entry has 32 zero bytes as its `prev_hash`.
    The canonical form is hashed for good, so it never changes:
    - an RFC 8785 JSON object with one member per column but `prev_hash` and `hash`, named as the column, always present (`null` when empty). `tenant_id` is in it;
    - ids as lowercase UUIDs, `seq` as a number, `ip` as `IPAddress.ToString()` (`203.0.113.7`, `2001:db8::1`, `::ffff:192.0.2.1`);
    - instants in UTC with exactly six decimals, cut rather than rounded (`2026-12-09T20:30:00.123456Z`);
    - `data` as the JSON object itself in canonical form, never as the stored text, since `jsonb` keeps neither the keys' order nor the spacing.*
  - *`CanonicalJson` is our own RFC 8785 writer (about 300 lines with its comments, no package: rule 7). It sorts keys by UTF-16 code units, writes numbers
    as ECMA-262 does, and refuses what the RFC refuses: a duplicate key, a lone surrogate, NaN or an infinity.
    For the audit log it's stricter than the RFC (`ExactNumbers`): it refuses a number with more digits than a double keeps (`9007199254740993`, `2.0000000000000001`),
    which the RFC rounds. `jsonb` stores every digit, so the hash must cover them all: otherwise an edit of a digit that rounding drops would leave the chain intact.
    The same number written another way is accepted (`1.50`, `15e-1`), and Postgres's own output (`1.50`, `1000000000000000000000` for `1e21`) verifies.*
  - *`AuditEntry.Chain(previous, …)` makes the tenant's next entry: `seq` and `prev_hash` from the previous link (or 1 and the zero bytes), then the hash.
    It holds what Postgres stores, so its hash is the one verify computes from the row: instants in UTC cut to the microsecond, and no IPv6 zone.
    It refuses a string longer than its column (in UTF-16 code units, never fewer than the characters Postgres counts), which Postgres would cut silently
    when the excess is spaces. It takes the tenant as an argument, since the hash covers it: saving still refuses an entry of another tenant than the context's.*
  - *`GET /api/v1/audit/verify` (`audit.verify`, in `AuditPermissions`; `sgc-admin` only in Phase 0) reads the tenant's entries one at a time in `seq` order
    and stops at the first broken link. The answer is a 200, broken or not:
    `{ intact, verifiedEntries, head: { seq, hash } | null, brokenLink: { seq, problem } | null }`, the hash in lowercase hex.
    The hash has no secret (ADR-0014): rewriting every entry from any point to the end, hashes included, or removing the last ones, leaves a chain that verifies.
    Only a head noted down earlier shows it, and Phase 5 anchors the head elsewhere. It checks each entry, in this order:
    1. `seq_gap`: its `seq` isn't the previous entry's plus 1, or 1 for the first;
    2. `prev_hash_mismatch`: its `prev_hash` isn't the previous entry's hash, or the zero bytes for the first;
    3. `hash_mismatch`: its hash isn't that of its content, or it holds what `Chain` never makes. That's data the canonical form refuses, or a row that
       can't even be read: a nil UUID for an id, an instant beyond the year 9999 (`timestamptz` holds it, `DateTimeOffset` doesn't), or an address
       with a netmask. Npgsql reads `203.0.113.7/8` as the address alone, so the module maps `ip` through `NpgsqlInet` and refuses a netmask.
       Such a row breaks the chain right after the last intact entry, whatever `seq` it holds. Any other failure while reading, such as a lost connection, is a 500.*
  - *For F2b, the appender (the form and these rules are recorded in [ADR-0023](../adr/0023-audit-chain-canonical-form.md)):
    - cuts each string to its `AuditEntry.*MaxLength` and removes NUL characters, which `Chain` leaves to it (F1's notes);
    - carries in `data`, as strings, any integer beyond 2^53 and any decimal that must stay exact, such as an amount: `Chain` refuses them as numbers;
    - reads the tenant's last link (`seq`, `hash`) under the advisory lock and passes it to `Chain`;
    - decides what `ApiHost` (Sgc.IntegrationTests) runs: it calls `AddAuditModule` since F3, so once that registers `AuditFactHandler`, a host with `RecordEvents`
      would run both the real handler and the recording stand-ins that `backend.md` says replace it.*
  - *Tests:
    - unit, in the new `Sgc.Modules.Audit.Tests` project (`CanonicalJsonTests`, `AuditEntryTests`, `AuditChainTests`):
      - the RFC's sample (section 3.2.3) and its UTF-8 bytes (3.2.4), its key-sorting example, the 24 number rows of Appendix B, the switches to an exponent,
        string escapes, and what the RFC refuses;
      - strict numbers: refused, and the same number written another way accepted;
      - an entry's exact canonical string, its numbering and link, instants, the IPv6 zone, addresses written in their RFC 5952 form,
        strings longer than their column, and refused details;
      - each break found at its first link: a removed entry or first entry, a changed entry, a changed entry whose hash was computed again,
        a first entry that doesn't link to the zero bytes, details the chain never holds (a digit that rounding drops, `1e400`, an array),
        and an entry that can't be read. Any other failure while reading goes up;
    - golden files (`AuditChainGoldenTests`; `Golden/entries.jsonl` and `Golden/chain.txt`): five entries with every column filled or empty,
      instants with an offset and finer than a microsecond, IPv4 and IPv6, escapes and Creole text, keys that sort differently by UTF-16 code units
      than by code points, nested values and numbers. Tests read them and never write them, and `.gitattributes` keeps Git from normalizing them.
      An independent script (Python's `json` and `hashlib`) checked them once and found the same canonical lines and hashes;
    - integration (`VerifyAuditChainTests`, Postgres as `sgc_app`): a chain saved through the module verifies after the round trip through `jsonb`, `timestamptz`
      and `inet`. Each change made behind the application's back is found at its first link: an edited number (`11`, a digit a double drops, `1e400`),
      an edit whose hash was computed again, a deleted entry, and an edit into what can't be read (a nil id or actor, the year 10000, a netmask).
      Another tenant's broken chain doesn't show. 403 without `audit.verify`, 401 without a session;
    - Mutation testing: each of 7 changes made a test fail: the IPv6 zone kept (integration), keys sorted in reverse (RFC and golden tests),
      strict numbers off (unit, and integration against Postgres), a refused entry not counted as a `hash_mismatch` (unit), no catch while reading (unit),
      no length check (unit), and `ip` mapped without `NpgsqlInet` (integration). Sorting with the culture's comparison doesn't build (CA1309).*
  - *Reviewed by `architecture-reviewer`: no blocker. Fixed from its findings: rows that can't be read (a 500 instead of a broken link), strings Postgres cuts
    silently, the netmask Npgsql drops (it asked for a test, which found the gap), the chain's limits stated plainly, problem codes defined by what verify found,
    `backend.md`'s tenant rule, and the address forms pinned. Left as they are: `problem` stays a string in the OpenAPI document, and the canonical form
    was described here and in the code only. The project owner then asked for an ADR: [ADR-0023](../adr/0023-audit-chain-canonical-form.md).*
- [x] **F4** `GET /api/v1/audit/entries` (`audit.read`): keyset pagination on `seq`, `pageSize` ≤ 100, filters on action and date range.

  *From D5, for F3 and F4: `AddAuditModule` registers `AuditPermissions`' constants with `services.AddPermissions(...)`.
  Otherwise the Host's build refuses the endpoints, whose permissions aren't in the catalog.*

  *Done in the Audit module (`Features/ListEntries`, `Domain/AuditErrors`). It's the first list endpoint, so it sets the paging contract of every later list,
  recorded in `backend.md` (Lists) rather than in an ADR (project owner, 2026-12-10):*
  - *Paging: `pageSize` (1–100, 50 by default) and an opaque `cursor`. The answer is `{ items, nextCursor }`, newest entry first by `seq`;
    `nextCursor` is `null` on the last page. The query reads one row more than the page to know whether another follows, and the cursor is the last item's
    `seq` as text. No total count, since counting a large log costs as much as reading it: the SPA keeps the cursors it visited to go back.
    An entry appended between two pages never shifts the next one.*
  - *Filters, each one narrowing the others, all in SQL before paging:
    - `action`: an exact match, repeated for "any of" (`action=a&action=b`), at most 20;
    - `from` (included) and `to` (excluded) on `occurred_at`: ISO 8601 instants with an offset (`2026-12-01T00:00:00-05:00`, `…Z`), up to seven decimals.
      A date alone or a time without an offset is a 400, since it would mean another instant in each time zone, and so is a `to` that isn't after `from`.
      Postgres keeps microseconds and Npgsql would cut a finer bound, so a bound is rounded up to the microsecond: "at or after" and "before"
      `12:00:00.0000001` keep their meaning.*
  - *An item is a flat object with every column but the tenant and the hashes: `seq`, `id`, `occurredAt`, `recordedAt`, `action`, `actorUserId`, `actorDisplay`,
    `onBehalfOfUserId`, `subjectType`, `subjectId`, `subjectDisplay`, `data` (a JSON object, `type: object` in the OpenAPI document), `ip`, `userAgent`,
    `correlationId`. Absent values are `null`, never left out.*
  - *Errors:
    - 400 `validation.failed`: `pageSize` `validation.range`; `cursor` `validation.format`, whatever is wrong with it, since it's opaque;
      `action` `validation.range` past 20; `action[i]` `validation.required` or `validation.length`; `from` and `to` `validation.length` (empty, or longer
      than any ISO 8601 instant) or `validation.format`; `to` `validation.range` when it isn't after `from`;
    - 400 `http.bad_request` when `pageSize` isn't a number; 401; 403 (`authorization.permission_missing`, `csrf.header_missing`);
    - 409 `audit.entries.unreadable` when the page, or the row read after it, holds an entry no appender makes. That's what verify reports as a broken link:
      a nil id or actor, the year 10000, a netmask, or details that aren't a JSON object or are nested deeper than a fact's can be (64 levels;
      the depth case is also added to verify's tests). The row after the page is read too, so such an entry also fails the page before its own.*
  - *`audit.read` is in `AuditPermissions` and the catalog. Only `sgc-admin` holds it in Phase 0 (D4's resolver leaves the audit module out of the read permissions).
    It's checked in any scope until Phase 1, like `audit.verify` (`PHASE-1` markers; Follow-ups). The query filter and row-level security keep the log
    to the request's tenant. The query projects to the response, so neither the tenant nor the hashes are read. Reading it isn't audited (ADR-0014).
    No migration: the `(tenant_id, seq)` unique index from F1 serves the scan (see Follow-ups for the filters).*
  - *HTTP JSON (`AddApi`) now nests up to 72 levels instead of 64: a fact's data may be 64 deep, and the list wraps it in three more,
    so the response failed after it had begun.*
  - *The OpenAPI artifact (`backend/artifacts/openapi/v1.json`) has the new operation. The web client is generated from it once G2 adds `api:gen`.*
  - *Tests:
    - unit (`ListAuditEntriesRequestValidatorTests`): page sizes, cursors (zero, signs, spaces, non-ASCII digits, beyond a `long`), the action count and each
      action's length, instants accepted and refused (no offset, a date alone, eight decimals, `+15:00`, February 30, before year 1, fullwidth digits),
      the length check before the pattern, and `to` compared with `from` as instants;
    - integration (`ListAuditEntriesTests`, Postgres as `sgc_app`): newest first with every field, `null`s and `{}`; every entry read once across pages,
      including a full last page; 50 by default; an entry appended between pages; actions (any of, exact match); bounds included and excluded, in another
      time zone, and finer than a microsecond; filters with paging; an empty log; another tenant's entries; 403 without `audit.read` or `X-CSRF`, 401;
      both kinds of 400; the deepest details an entry holds (64 levels); and the 409 for each unreadable row (also details that are an array or `null`),
      on its page and on the page before it, while the page after it still reads;
    - `CurrentUserTests`: the admin's permissions include `audit.read`, the author's still don't;
    - Mutation testing: each of 15 changes made a test fail: the cursor off by one, `from` exclusive, `to` inclusive, no look-ahead row, the cursor taken
      from the look-ahead row, oldest first, the action filter ignored, no catch, `JsonException` not caught, bounds cut rather than rounded up,
      details that aren't an object let through, the response's depth left at 64, `to` equal to `from` accepted, the offset optional, and 21 actions accepted.*
  - *Reviewed by `architecture-reviewer`: no blocker. Fixed from its findings: the deepest details failed the response (a 500), details that aren't an object
    were a 500 rather than a 409, the error codes listed here, the file split past 150 lines, and the projection. Noted: `audit.read` and `audit.verify`
    in any scope (Follow-ups). Left as it is: the catch also covers writing the query's parameters, as verify's does, and every bound is UTC.*

  *For G3 and G6: the audit log page passes `nextCursor` back as `cursor` and keeps the visited cursors for "previous". It shows `audit.entries.unreadable`
  with its own message, beside **Verify chain**. `data`'s members vary by action: G6 decides how the table shows them.*

### G. Web migration ([ADR-0012](../adr/0012-frontend-react-spa.md))

- [x] **G1** Convert to a Vite SPA:
  - Vite with the React, TanStack Router, Tailwind and Paraglide plugins;
  - `index.html` and `main.tsx` (RouterProvider, QueryClientProvider, ThemeProvider);
  - keep Paraglide's URL-prefix strategy (FR default);
  - rewire the files that still import code deleted in A2: `theme.ts` (`createServerFn` → client-side theme persistence),
    `routes/index.tsx` and `SideBar.tsx` (better-auth client), `_main.tsx` and `_main/dashboard.tsx` (`getSession`, `markTourCompleted`).
    Stub what G4–G6 replace so the build is green;
  - delete the `_main/sops*` routes. The SOP list returns in Phase 2 against the new API; the prototype version stays at tag `prototype-ts`.

  *Done 2026-12-10. The project owner weighed TanStack Start's per-route rendering (SSR for the heavy pages, prerendering for the others)
  and kept ADR-0012's SPA (2026-12-10). SSR doesn't send less JavaScript: the editor and the canvas need all of theirs before they can be used,
  and SSR would bring back a Node server next to the Host and a second BFF. The heavy pages get lighter by separating reading from editing (Follow-ups).*
  - *Each route's component is its own chunk (`autoCodeSplitting`). Measured, gzip: 103 KB of JavaScript shared by every page (React DOM 54 KB,
    TanStack Router 26 KB, Query 7 KB, React 3 KB, Paraglide's runtime 8 KB of which 6 KB is a URLPattern polyfill), so 111 KB for the landing page,
    116 KB for the dashboard opened directly, and 7 KB more to go from the landing page to the dashboard. CSS: 6 KB. For G2's budget.*
  - *The theme is stored in `localStorage` (`sgc.theme`, as `docs/UI.md` asks), and a missing or unknown value means light. `public/theme-init.js`
    applies it before the first paint. It's a file rather than an inline script so that a CSP can stay at `script-src 'self'`.
    It isn't fingerprinted, so I6 serves it without long-lived caching, like `index.html`.*
  - *After a deploy, a page opened before it can ask for a chunk the new build no longer has. `src/lib/reload-on-stale-chunk.ts` reloads the page
    on Vite's `vite:preloadError`, and not again within 10 seconds, so a chunk that is really missing can't make it loop.*
  - *Stubs: `src/features/session/stub.ts` stands in for the session (G4) and the tour preference (G5). `_main` has no guard yet, the landing form goes
    straight to the dashboard, and Sign out goes to `/`. The dashboard shows `nav_dashboard` until G6. The sidebar's other links and the tour's steps
    still point to pages that don't exist (G5). No new UI strings.*
  - *The devtools load only in development (`import.meta.env.DEV`): none of their code is in the build. Vitest runs with `--no-experimental-webstorage`,
    because Node 25 and later define a `localStorage` that hides jsdom's.*
  - *Tests: the theme provider, `theme-init.js` reading the key that `theme.ts` writes, and the reload. Mutation testing: 13 of 14 changes made a test fail.
    The one left (`!== "light"` for `=== "dark"`) is equivalent.*
  - *Checked: `vite build`, `tsc --noEmit`, `vitest run`, and Biome on the changed files. In headless Chromium, `/`, `/en/`, `/ht/`, `/dashboard`
    and `/en/dashboard` render in their language, with `<html lang>` following the URL.*
- [x] **G2** Dependencies: remove the packages listed in ADR-0012 and **pin every version exactly**. Scripts: `dev`, `build`, `preview`, `check`, `lint`, `format`, `typecheck`, `test`
  (`api:gen` moved to G3 with its package, the project owner, 2026-12-10).
  Exclude the generated `src/paraglide/` from `biome.json` (181 of the 184 current `npm run check` errors come from it) and make `check` pass.
  Following `CLAUDE.md` rule 7, also remove the packages Phase 0 doesn't use:
  - `@xyflow/react` and `@tiptap/*`: no code uses them yet; they come back in the phases that need them;
  - `@tanstack/match-sorter-utils` (unused), `@tanstack/react-router-ssr-query` (SSR only);
  - `dotenv`, `tsx`, `@types/pg` (prototype server and seed only).

  *Paraglide's plugins as a pinned package (the project owner, 2026-12-10). `project.inlang/settings.json` loads them from `cdn.jsdelivr.net`
  with floating major versions (`@4`, `@2`), and the compiler downloads and runs them on every build: the local cache is only a fallback, and it's gitignored.
  A new release, a compromised one or the CDN being down changes or breaks the build without a change in the repo. Install `@inlang/plugin-message-format`
  as an exact devDependency (4.4.4, MIT: the note below says why not 4.6.4) and point `modules` at `./node_modules/@inlang/plugin-message-format/dist/index.js` (paths are relative to `web/`).
  Drop `@inlang/plugin-m-function-matcher`, which only the Sherlock VS Code extension uses. Tried on a copy of `web/` on 2026-12-10: it compiles with no URL in the settings.*

  *Frontend budget (the owner's decision on 2026-12-07). Some users may be on slow or mobile connections, so the first load stays small:*
  - *the shell's initial JavaScript (landing, login redirect, dashboard) stays under about 200 KB gzip, and its CSS under about 30 KB gzip.
    Fix the exact numbers once G1's build can be measured, and write them down in `docs/UI.md`;*
  - *each route is its own chunk. Heavy libraries (the TipTap editor in Phase 2, the xyflow canvas) load only on the routes that use them, never in the initial bundle;*
  - *`npm run size` (a short Node script, no package, `CLAUDE.md` rule 7) gzips the build's initial chunks and fails above the budget;*
  - *the Host serves the files pre-compressed with long-lived caching for fingerprinted assets (`MapStaticAssets`), and `index.html` without caching (I6).*

  *Done 2026-12-10, in two commits: the agreed removal and pinning, then the updates of vulnerable packages (below).*
  - *Removed: ADR-0012's list and the packages listed above. Also, with the project owner's agreement: `@tailwindcss/typography` (unused),
    `@inlang/cli` and its `machine-translate` script (it sends our strings to an outside translation service), `@tanstack/devtools-vite`
    (redundant since G1 loads the devtools only in development) and `@tanstack/react-devtools` (a shell built on Solid: `Devtools.tsx` renders
    the router and query panels directly). Kept although unused today: `zod`, `@tanstack/react-form` and `@tanstack/react-table`, for G6.*
  - *`dependencies` holds only what ships to the browser; the rest is in `devDependencies`. `.npmrc` sets `save-exact=true`, so a later `npm install`
    pins too. `node_modules` went from 488 MB and 280 top-level packages to 307 MB and 148.*
  - *Paraglide: 4.4.4 rather than 4.6.4. From 4.4.5 on, the plugin depends on `@inlang/sdk` 3 or 4 while Paraglide uses 2.9.3, and 4.6.4's SDK
    pulls in `@lix-js/sdk`: 84 MB unpacked before its WebAssembly toolchain, for a self-contained 170 KB file. 4.4.4 depends only on `flat`
    (12 KB, BSD-3-Clause). Both versions compile our messages into the same 95 files, byte for byte, and the build works with the plugin cache deleted.*
  - *Budget (the project owner, 2026-12-10): 150 KB of JavaScript and 20 KB of CSS per shell page, gzip, written down in `docs/UI.md` (§4).
    `npm run size` (`scripts/check-size.mjs`) reads the build manifest (`build.manifest`) and measures the landing page at 107 KB, the dashboard at 112 KB,
    and 6 KB of CSS. Its KB are 1,024 bytes at gzip's highest level, so it reads lower than Vite's output (G1's 111 and 116 kB).
    It fails above a limit, listing the files, and when a page's route file is missing from the manifest, so a renamed route can't skip the check.*
  - *`dev` runs with `--strictPort`: Keycloak accepts redirects only to port 3000 (D1), so a busy port fails at once instead of breaking sign-in.*
  - *`biome.json` is migrated to Biome 2.4.15. It excludes `src/paraglide` and now also checks `scripts/` and `public/theme-init.js`.*
  - *Vulnerable packages, the second commit (the project owner, 2026-12-10). `npm audit` found 14 known vulnerabilities (1 critical, 9 high),
    all already on `main` and none in what ships to the browser: the Vite dev server, Vitest, build tools (`seroval`, `postcss`, `undici`, `browserslist`…)
    and `zod`, which no code uses yet. Updated: `vite` 8.4.2, `vitest` 4.1.12, `zod` 4.6.7, and the TanStack Router packages to a set built on
    `router-core` 1.172.0 (`react-router` 1.171.0, `react-router-devtools` 1.167.5, `router-plugin` 1.170.1). `npm audit fix` updated the indirect
    packages within their ranges. `npm audit` now finds none. The shell got slightly smaller (106 KB and 111 KB).
    `@tanstack/store` is now there twice (0.11 for the router, 0.9 for React Form): G6's form pages load about 2 KB more until React Form moves to 0.11.*
  - *Licenses, for I7's gate: the 27 packages that ship to the browser are MIT, except `lucide-react` (ISC) and `isbot` (Unlicense, through the router),
    all allowed by ADR-0015. Outside its list, and all used only in development or the build: MIT-0 (2 packages), CC0-1.0 (`mdn-data`),
    CC-BY-4.0 (`caniuse-lite`'s browser data) and BlueOak-1.0.0 (`lru-cache`). `@inlang/plugin-message-format` and `sqlite-wasm-kysely` have no
    license field in `package.json`; their LICENSE files are MIT.*
  - *Tests: `scripts/check-size.test.mjs`. Mutation testing: 10 of 11 changes made a test fail. The one left (`includes` for the exact route match)
    is equivalent, since no route key contains another route's path.*
  - *Checked after each commit: `npm ci` from the lockfile and a clean `npm ls`; `check`, `typecheck`, `test`, `build` and `size` pass.
    `size` fails with a 1 KB budget and lists the files. Headless Chromium renders `/`, `/en/` and `/ht/dashboard` from `npm run dev` (port 3000,
    with the devtools) and from `vite preview`, with no console error.*
- [x] **G3** API layer:
  - `npm run api:gen` (`openapi-typescript`, exact version), moved from G2 so that the package arrives with its first use;
  - `src/api/schema.d.ts` (generated, committed);
  - `src/api/client.ts` (openapi-fetch, `X-CSRF`, ProblemDetails mapping, 401 → `/bff/login?returnUrl=`);
  - per-feature query hooks.

  *From C4: every problem has a `code`. A 400 with the code `validation.failed` has `errors`, which map each camelCase field to one code
  (`validation.required`, `validation.length`, `validation.range`, `validation.format`, or a module's own). The UI shows the message `messages/*.json` keeps for each code.
  Codes carry no arguments, since the form's zod schema knows the limits. A 400 can also be `http.bad_request` with no `errors` (malformed JSON, missing body).*

  *From D2: a 401 means no session: navigate to `/bff/login?returnUrl=<current path>`. To sign out, `POST /bff/logout` (with `X-CSRF`, like every call),
  then `window.location.assign(redirectUrl)`. A sign-in that fails after Keycloak lands on `/` with no message yet.*

  *From C6:
  - `api:gen` reads `backend/artifacts/openapi/v1.json`, which the backend build writes.
  - Ids are UUID strings, and every problem has a required `code`.
  - The `csrf` security scheme documents the header, but `openapi-typescript` ignores security schemes, so `client.ts` adds `X-CSRF: 1` to every request.
    A 403 with `csrf.header_missing` means a request went out without it; tell it apart from a missing permission (D4, also 403) by its code.
    A request without the header can also get 400 `http.bad_request` first, when its route, query or body doesn't bind.
  - Numbers go out as JSON numbers: the API refuses `"3"` where it expects `3`.*

  *Done 2026-12-10.*
  - *Packages (rule 7, ADR-0015): `openapi-fetch` 0.17.0 (MIT) ships, with its types-only `openapi-typescript-helpers`: 2.5 KB gzip.
    `openapi-typescript` 7.13.0 (MIT) is dev only and brings 24 packages: MIT, ISC, Apache-2.0, `MIT OR CC0-1.0`, and `argparse` (Python-2.0,
    through `js-yaml`) for I7's gate. It declares a peer dependency on TypeScript `^5.x`, so an `overrides` entry in `package.json` gives it our 6.0.3
    (the project owner, 2026-12-10; see the Follow-ups). Two runs of `api:gen` give the same file, and a Host build rewrites `v1.json` unchanged.*
  - *`client.ts`: `createApiClient({ fetch, navigate })` and the app's `api`. Every request goes to `window.location.origin` with `X-CSRF: 1`
    and same-origin credentials. A 401 navigates once, however many calls fail together, to `signInUrl()`: `/bff/login?returnUrl=` and the current
    path and query, language prefix included. On `/bff/user` a 401 means signed out, so it doesn't navigate. `unwrap()` returns the data
    (`undefined` for a 204) or throws an `ApiError`. When no response arrives (`fetch`'s `TypeError`), the code is `network.unreachable`
    (status 0), which exists only on the client. A cancelled call, or a success whose body isn't JSON (a fallback HTML page), rejects as it did.*
  - *`errors.ts`: `ApiError { status, code, fieldErrors, detail }`. `validation.failed`'s `errors` give one code per field, the first of each list.
    An error body that isn't a problem gets `http.error`, the code the backend gives a status without a reason phrase.*
  - *`error-messages.ts`: a code's key is `err_` and the code with its dots as underscores (G8). The file lists 19 codes with their `m.err_*` function,
    so the bundle holds only the error messages; any other code shows `err_unknown`. 20 messages in `fr`, `en` and `ht` (HT drafted, for review).*
  - *`query-client.ts`: queries retry a network error or a 5xx twice, never a 4xx. Mutations never retry. `main.tsx` uses it.*
  - *Hooks. Every query passes TanStack Query's `signal`, so cancelling it aborts the request.*
    - *`features/session/queries.ts`: `currentUserQuery` and `useCurrentUser()` (`null` on a 401 or a 404 `identity.user.not_found`), `signOut()`
      and `useSignOut()`, and `useUpdatePreferences()`, which ends once the user is reloaded;*
    - *`features/branding/queries.ts`: `useBranding()` and `useUpdateBranding()`, which keeps the returned branding and reloads the user,
      or reloads the branding on a 409 `tenancy.branding.concurrent_change`;*
    - *`features/audit/queries.ts`: `useAuditEntries(params)`, keyed by every parameter, and `useVerifyChain()`, which runs only through `refetch()`.*
  - *Bundle: the shell grows by 0.2 KB (landing 106 KB, dashboard 111 KB), since no route imports the hooks yet. With all of `src/api` and the hooks
    imported, it's 115 KB and 119 KB. Of those 8.5 KB, the error messages (each holds its three languages) are the largest part, then `openapi-fetch`
    and TanStack Query's mutation code. Tailwind also read the new tests and added its `filter` utility, from `list.filter(…)`. `styles.css` now
    leaves out the tests, `src/test` and `schema.d.ts` (`@source not`), and the CSS is byte for byte what it was.*
  - *Tests: `src/api/{client,errors,error-messages,query-client}.test.ts` and `features/{session,branding,audit}/queries.test.tsx` (71 tests),
    with the helpers `src/test/fetch.ts` and `src/test/query-client.tsx`. Mutation testing: 49 of 51 changes made a test fail. The two left are
    equivalent. One drops `credentials: "same-origin"`, the Fetch default, kept because ADR-0012 names it. The other drops `shouldRetry`'s
    `instanceof ApiError`, which TypeScript needs: at run time, another error has no status.*
  - *Checked: `npm ci` and `npm audit` (no vulnerabilities); `check`, `typecheck`, `test` (84 tests), `build` and `size` pass.
    Headless Chromium renders `/`, `/en/` and `/ht/dashboard` from `npm run dev`. The only console warning is G5's duplicate key.*
- [x] **G4** Session:
  - `useCurrentUser()` on `/bff/user`; `_main` `beforeLoad` redirects anonymous users to the landing page `/`;
  - the landing page reuses the prototype's left panel with a **Sign in** button (no password form);
  - Sign out in the TopBar.

  *From D3:
  - `/bff/user` returns `id`, `displayName`, `email`, `locale`, `theme` and `tourCompleted`. A 404 `identity.user.not_found` (a session whose user
    isn't in this tenant) counts as signed out, like a 401.
  - A sign-in that SGC refuses lands on `/?error=<code>`, for now only `identity.user.deactivated`: show that code's message on the landing page.*

  *From D5: `/bff/user` also returns `tenant` (`displayName`, `accentColor`) and `permissions` (names, in ordinal order).*

  *From G3: `useCurrentUser()`, `currentUserQuery`, `signOut()` and `useSignOut()` exist (`features/session/queries.ts`), and so does `signInUrl()`
  (`api/client.ts`) for the **Sign in** button. In `_main`'s `beforeLoad`, `context.queryClient.ensureQueryData(currentUserQuery)` gives `null`
  for an anonymous visitor: redirect to `/`. Any other failure, such as `tenancy.tenant.not_found`, is an `ApiError`: show `errorMessage(error)`.
  Show `/?error=<code>` with `messageForCode(code)`, which shows `err_unknown` for a code it doesn't know, never the parameter itself.*

  *From G9: with `dotnet run --project backend/src/Sgc.AppHost`, sign-in works at `http://localhost:3000`. G9's checks drove it with `curl`
  and a cookie jar, and in Chromium over the DevTools protocol: both can check G4's guard, landing page and Sign out end to end.*

  *Done 2026-12-10.*
  - *Guard: `_main`'s `beforeLoad` loads `currentUserQuery`. An anonymous visitor goes to `/?redirect=` and the path and query asked for, without
    the language prefix, which the router adds back. Any other failure shows `_main`'s error page: `session_error_title`, `errorMessage(error)`,
    and a **Try again** button that runs the guard again (`router.invalidate()`). When the user query reads `null` later (the session expired,
    or ended in another tab), the shell runs the guard again, which sends the user to the landing page.*
  - *`currentUserQuery` stays fresh for a minute (`staleTime`), so the shell reads what the guard loaded without a second `/bff/user`.
    After that minute, regaining focus asks again. An API call that gets a 401 still signs in again at once (G3).*
  - *Landing page: the prototype's left panel, then a **Sign in** link to `signInUrl()`, which comes back to `redirect` or `/dashboard`
    with the page's language prefix. `validateSearch` keeps `redirect` only when it's a path on this site, not `//host`, `/\host` or an
    absolute URL; the BFF checks it too (D2). `?error=<code>` shows `messageForCode(code)` in an alert. A signed-in visitor goes on to `redirect`
    or `/dashboard`. When `/bff/user` fails, the landing page still shows. The email and password form and its three messages are gone.*
  - *Sign out: `SignOutButton` (`features/session`) stays in the SideBar, where the prototype had it (the project owner, 2026-12-10; the task said
    TopBar). It's disabled while signing out and after, so it sends one request. When signing out fails, it shows the error's message and the user
    stays signed in. It uses G3's `signOut()`, which navigates to the end-session URL the Host returns (see sign-out as a form POST in the Follow-ups).*
  - *`src/lib/navigate.ts`: `assignLocation()` is the app's one full-page navigation, so tests can replace it (jsdom can't navigate).
    The client's sign-in and `signOut()` use it.*
  - *Messages: `session_error_title` and `c_retry` in `fr`, `en` and `ht` (HT drafted, for review). `login_email`, `login_password`
    and `login_forgot` are removed.*
  - *Bundle: landing 114.5 KB (was 106.4), dashboard 120.5 KB (was 110.9), CSS 5.9 KB. Most of the growth is G3's code, now imported:
    the error messages, `openapi-fetch` and TanStack Query's hooks. The error messages land in Paraglide's shared chunk (Follow-ups).*
  - *Tests: `src/features/session/sign-in.test.tsx` (15 tests: the landing page, the guard, its error page, a session that ends) renders
    the whole app with `renderApp(path)` from `src/test/app.tsx`. `SignOutButton.test.tsx` has 3, and the client one more (its default navigation).
    Mutation testing: 24 of 25 changes made a test fail. The one left drops the shell's `return null` for a `null` user: nothing in the shell
    reads the user until G5, and TypeScript needs it then.*
  - *Checked: `check`, `typecheck`, `test` (106 tests), `build` and `size` pass. End to end with `dotnet run --project backend/src/Sgc.AppHost`,
    in headless Chromium over the DevTools protocol, as `admin@demo.test`:*
    - *`/en/dashboard?tab=2` goes to `/en/?redirect=%2Fdashboard%3Ftab%3D2`, and **Sign In**, through Keycloak, comes back to `/en/dashboard?tab=2`
      with the shell;*
    - *signed in, `/en/?redirect=%2Fsettings` goes on to `/en/settings`, and `/en/` to `/en/dashboard`;*
    - *the SideBar's button posts `/bff/logout` and lands on `/`. Then `/bff/user` answers 401, signing in again shows Keycloak's login form,
      and the guard is back;*
    - *`?error=identity.user.deactivated` shows its message, and an unknown code the general one. The only console error is G5's duplicate key.*
- [x] **G5** Layout:
  - Sidebar and TopBar use the real user and tenant; product tour completion goes through `PATCH /me/preferences`;
  - the nav shows only *Dashboard*, *Audit*, *Settings* (other items come back with their phases).

  *From D3: `PATCH /api/v1/me/preferences` with `{ "tourCompleted": true }`, and `locale` or `theme`: a property left out keeps its value.
  `locale` and `theme` are null until the user picks one; keep today's behavior for null (the URL's locale, the stored theme).*

  *From D5: the tenant's name comes from `/bff/user`'s `tenant`: the shell needs no call to `GET /api/v1/tenant/branding`.*

  *From G2: `ProductTour` keys its steps by `path + title.name`, and `title.name` is `"title"` for every step, so the first and last steps
  (both `/dashboard`) share a key and React warns in development. Give each step its own key when G5 reworks the steps.*

  *From G3: `useUpdatePreferences()` (`features/session/queries.ts`) saves and ends once the user is reloaded.*

  *From G4: the SideBar's name and the tour preference still come from `features/session/stub.ts`: delete it. `_main`'s layout already reads
  `useCurrentUser()`, which `beforeLoad` filled. The menu buttons' `aria-label`s are hardcoded in French ("Ouvrir le menu" in `TopBar.tsx`,
  "Fermer le menu" in `SideBar.tsx`), from the prototype: give them messages.*

  *Done 2026-12-11.*
  - *SideBar: the organization's name heads it, from `/bff/user`'s `tenant`, above "SGC". "BY KONBITEK" is gone, since the footer says who
    develops SGC. Below the nav: the user's initials, name and email (the email only when it isn't the name). The role badge is gone too:
    `/bff/user` gives permissions, not roles, which come from SGC in Phase 1. `RoleBadge` and `RoleKey` are deleted.*
  - *Nav: Dashboard and Audit, then Settings. `Link` marks the current page (`aria-current`, sub-pages included) and styles it. `/audit` and
    `/settings` are routes with only their heading, for G6 (see G6). The other items' messages, and their tour steps', stay for their phases.*
  - *Tour: it opens by itself while `tourCompleted` is false. Finishing or skipping it saves `{ "tourCompleted": true }`, once: taking it again
    from the TopBar saves nothing. If saving fails, it opens again on the next visit. Four steps, each with its own key: Dashboard, Audit, Settings,
    and a last one. The last step and its button no longer talk about creating a document, which Phase 0 can't do.*
  - *Language and theme, saved and applied (the project owner, 2026-12-10):*
    - *the TopBar's switchers save first (`PATCH /api/v1/me/preferences`) and are disabled meanwhile. A saved language loads the page again in it;
      a saved theme applies. When saving fails, nothing changes and a toast says why;*
    - *a saved language wins over the page's: `_main`'s guard loads the page again in it, and stays pending meanwhile, so the shell never shows
      in the other language. A saved theme replaces the browser's (`useSavedTheme`). Null keeps today's behavior;*
    - *on the landing page, nobody is signed in: the switchers apply at once and save nothing, as before;*
    - *a browser that has never seen the user shows its own theme until `/bff/user` answers.*
  - *`useUpdatePreferences()` puts what was saved in the cached user before reloading it, so a failed reload doesn't bring back the old choice.*
  - *`stub.ts` is deleted. The layout reads the user with `useSuspenseQuery`: the guard loaded it.*
  - *Messages: the menu buttons, the theme toggle (which now says which theme it switches to), the footer and the toast's close button.
    12 new messages, and `tour_finish` and `tour_ready_desc` reworded, in `fr`, `en` and `ht` (HT drafted, for review). The menu buttons are
    44 px. `Toast` used a border token that doesn't exist (`border-border-col`), now `border-border`.*
  - *Bundle: landing 112.0 KB (was 114.5: the tour's old steps left the shared messages chunk), dashboard 121.3 KB (was 120.5), CSS 5.8 KB.*
  - *Tests: `src/components/shell.test.tsx` (20 tests: the SideBar, the nav, the tour, the theme and the language) renders the whole app with
    `renderApp`. `src/lib/initials.test.ts` (9), and one more for `useUpdatePreferences()`. Mutation testing: 40 of 42 changes made a test fail.
    The two left change nothing a test can see: dropping the email's `null` check only renders an empty line (TypeScript needs the check),
    and dropping the active link's classes changes only its look (checked in the browser).*
  - *Checked: `check`, `typecheck`, `test` (136 tests), `build` and `size` pass. End to end with `dotnet run --project backend/src/Sgc.AppHost`,
    in headless Chromium over the DevTools protocol, as `author@demo.test` (the exit demo's accounts are left as they were):*
    - *the SideBar shows `Organisation démo` and the user's email; the nav lists the three pages, the dashboard's marked and styled as current;*
    - *the tour opens, visits `/audit`, `/settings` and `/dashboard`, and finishing it answers 204; after a reload, it doesn't open again;*
    - *the dark theme applies once saved, and again after clearing the browser's storage;*
    - *switching to English loads `/en/dashboard`, footer included, and then `/settings` loads as `/en/settings`;*
    - *signed out, the landing page's switchers apply at once and save nothing. No console error: the duplicate key from G2 is gone.*
    - *The API can't set a preference back to null, so `author@demo.test` is left with `fr`, `light` and the tour completed.*
- [x] **G6** Pages:
  - Dashboard (welcome plus tenant name);
  - Settings → Branding (TanStack Form; read-only without permission);
  - Audit log (TanStack Table, server pagination, **Verify chain** button).

  *From D4: "read-only without permission" needs the user's permissions in the SPA. ADR-0006 lists a permissions summary in `GET /bff/user`, which D2–D4
  didn't add (no task listed it). Add it before G6: decide its shape (the permission names the SPA needs, such as `tenancy.branding.manage`),
  and how `IPermissionResolver`, which answers for one permission at a time, lists them. `sgc-admin`'s "every permission" needs the catalog of ADR-0007,
  or the list of permissions the SPA asks about. Leaving the summary out would amend ADR-0006 (`/adr`).*

  *Scheduled as D5 (project owner, 2026-12-09): `GET /bff/user` returns `permissions` and `tenant`.*

  *From D5: Settings → Branding is editable when `/bff/user`'s `permissions` contains `tenancy.branding.manage`, and read-only otherwise.
  The PUT still answers 403 `authorization.permission_missing` without it. After a save, fetch `/bff/user` again: its `tenant` shows the stored branding.*

  *From E2: `PUT /api/v1/tenant/branding` returns the stored branding (200), and refuses with 409 `tenancy.branding.concurrent_change`
  a save that another one overtook: show its message and load the branding again.*

  *From G3: `useBranding()` and `useUpdateBranding()` (`features/branding/queries.ts`) already reload the user after a save and the branding after a 409.
  `ApiError.fieldErrors` holds a `validation.failed`'s code per field. `useAuditEntries(params)` and `useVerifyChain()` are in `features/audit/queries.ts`.
  For paging, `placeholderData: keepPreviousData` keeps the current page on screen while the next one loads.*

  *From G4: only `/dashboard` exists under `_main`. Any other path, such as `/audit` today, shows TanStack Router's default not-found page,
  in English and outside the guard. Give `__root` a `notFoundComponent` with messages.*

  *From G5: `_main/audit.tsx` and `_main/settings.tsx` exist, with only their heading, so that the nav and the tour stay in the shell.
  Build the pages in them. The TopBar already shows each page's title in an `h1`, as the dashboard's own heading does: keep one `h1` per page.*

  *Done 2026-12-11.*
  - *Every page of the shell starts at `h2`: the TopBar holds the page's `h1`. The dashboard shows the organization's name above "Bienvenue, {name}".*
  - *Settings → Branding:*
    - *TanStack Form, with zod schemas that mirror E2's validator, in its order and with its codes (`features/branding/schemas.ts`).
      The contrast rule is in `lib/contrast.ts`: `AccentColorRule`'s luminance, and 4.5:1 with white or near-black text;*
    - *a field shows its first code's message as the user types. The API's field codes show next to their fields, until the field changes;*
    - *Save is disabled while saving. The form then starts again from what the API stored (the name trimmed, the color in lowercase),
      and the SideBar shows the new name once `/bff/user` reloads. A 409 shows its message and the branding the other save stored;*
    - *a color picker sits beside the `#rrggbb` field;*
    - *without `tenancy.branding.manage`, the fields are read-only, with no Save button and a note that says why;*
    - *the route's loader fetches the branding. A failure shows `PageError` inside the shell, with a button that tries again.*
  - *Audit log:*
    - *TanStack Table with `manualPagination`, 50 entries a page, newest first;*
    - *columns: date, action, by, subject, details, IP. The date is numeric (`formatDateTime`, `lib/format.ts`). The action shows its message,
      or its code for an action the SPA doesn't know yet. "By" shows the actor's name, else their id, else "System";*
    - *details by action: a first sign-in says so. A branding change lists only what changed, before → after, with a swatch for a color.
      An action the SPA doesn't know lists its data's members;*
    - *Previous and Next follow the cursors, which the page keeps in its state. Next is disabled while the next page loads, and on the last page;*
    - *`audit.entries.unreadable` shows its message, with a button that tries again;*
    - ***Verify chain** checks only when asked. It says the chain is intact (the entries verified, and the last entry's number and hash),
      or where it breaks and why.*
  - *Permissions (`features/session/permissions.ts`, `can()`):*
    - *without `audit.read`, the nav and the tour leave the audit log out, and `/audit` shows a notice without asking the API;*
    - *Verify chain shows only with `audit.verify`. In Phase 0, only `sgc-admin` holds either.*
  - *`__root`'s `notFoundComponent`: in the page's language, outside the shell, with a link home.*
  - *API: the OpenAPI document types `JsonObject` (an audit entry's `data`) as an object with any members (`additionalProperties`).
    The client now types `data` as `{ [key: string]: unknown }`, not `Record<string, never>`. `ApiConventionsTests` covers it; the client is regenerated.*
  - *Messages: 40 new, in `fr`, `en` and `ht` (HT drafted, for review). `Button` and `Card` used the border token that doesn't exist
    (`border-border-col`); they now use `border-border`.*
  - *Loading:*
    - *the routes' loaders start each page's data with the route. `vite.config.ts` now splits loaders into their own chunks, as it does components:
      otherwise the audit and branding queries, with TanStack Query's observer, would load with the landing page;*
    - *`useSignedInUser()` has its own module for the same reason;*
    - *a page of the audit log stays fresh for 5 seconds, so the page doesn't fetch again what its loader just fetched.
      Entries are appended through the outbox, a moment after the action, so a new one shows the next time the page opens or reloads.*
  - *Bundle: landing 115.3 KB (was 112.0), dashboard 125.6 KB (was 121.3), CSS 6.2 KB. Most of the rest is the new messages,
    which every page loads (see the messages chunk in Follow-ups). The settings chunk is 33 KB (TanStack Form and zod) and the audit chunk 16 KB (TanStack Table);
    both load with their page only.*
  - *Tests:*
    - *`features/branding/settings.test.tsx` (9) and `features/audit/audit-log.test.tsx` (15) render the whole app at the page with `renderApp`;*
    - *`shell.test.tsx` has three more: the dashboard, the not-found page, and the nav and tour without `audit.read`;*
    - *unit tests for `lib/contrast.ts`, `lib/format.ts` and the zod schemas.*
  - *Mutation testing: 96 of 100 changes made a test fail. The four left change nothing a test can see:*
    - *`>= 4.5` as `> 4.5`: no `#rrggbb` color lands exactly on 4.5;*
    - *not awaiting the audit loader's prefetch: the page shows its placeholder instead of waiting, and ends the same;*
    - *the tour's clamp on its last step, where Next finishes instead;*
    - *`useSignedInUser()`'s null check, which the guard makes unreachable.*
  - *Checked: `check`, `typecheck`, `test` (207 tests), `build` and `size` pass. Backend: `build` and `format` pass, and `Sgc.Shared.Tests` (289 tests).
    The backend's NuGet audit failed the restore, on main too (`Microsoft.Bcl.Cryptography` 10.0.2, CVE-2026-128145, fixed in 10.0.16):
    it was switched off for these local runs only, and the fix goes in its own pull request.*
  - *End to end with `dotnet run --project backend/src/Sgc.AppHost`, in headless Chromium over the DevTools protocol, 24 checks:*
    - *as `admin@demo.test`:*
      - *the dashboard welcomes "Admin Démo" in Organisation démo, with one `h1`;*
      - *the audit log asks for its first page once, lists the sign-in with a numeric French date, and Verify chain says intact;*
      - *`#777777` is refused before anything is sent. A save answers 200, the SideBar shows the new name, and the form shows the color in lowercase;*
      - *the audit log then shows both changes before → after, colors included, and the chain still verifies;*
      - *`/nulle-part` shows the not-found page;*
    - *as `reader@demo.test`: the nav has no audit log; the form is read-only, with no Save button; the API refuses a save
      (403 `authorization.permission_missing`); and `/audit` shows the notice without asking the API;*
    - *no console error. Screenshots at 1280 and 375 px: on a phone, the audit table scrolls sideways inside its card;*
    - *both accounts are left as they were: the seeded branding (`Organisation démo`, `#1d4ed8`) and the tour not completed.
      The runs added their sign-ins and branding changes to the development audit log, which is append-only.
      The reader's first sign-in created its SGC user.*
- [x] **G7** Theming: tenant accent color as a CSS variable. Remove the hardcoded hex colors from the landing page (use tokens from `styles.css`).

  *From E2: the API accepts an accent when white **or** near-black (`#0f172a`) text on it reaches 4.5:1, so write on the accent in whichever of the two
  contrasts more (`#f59e0b` needs near-black). Keep `--text` equal to `AccentColorRule.NearBlack`. Where the accent itself is text on a light surface
  (links, `--accentT`), the API doesn't guarantee 4.5:1: check that case here.*

  *From D5: the accent is `/bff/user`'s `tenant.accentColor`.*

  *From G5: hex colors remain outside the landing page too: the TopBar's buttons (tour, language, theme), the SideBar's logo and `Avatar`.
  Those three TopBar buttons are also 32 px high, below `docs/UI.md`'s 44 px touch targets.*

  *Done (2026-12-11):*

  - *The organization's accent (`lib/accent-palette.ts`, `accentPalette()`):*
    - *`_main`'s root takes the class `tenant-accent` and six `--tenant-*` variables, computed from `/bff/user`'s `tenant.accentColor`;*
    - *`styles.css` maps them onto the theme's `--accent`, `--onAccent`, `--accentL`, `--accentT`, `--sbActive` and `--sbActiveT`, per theme;*
    - *a branding change reloads the user, so the shell changes at once. An accent that isn't `#rrggbb` keeps the default colors.*
  - *How the accent is used:*
    - *it fills primary buttons and the SideBar's mark as it is, in both themes;*
    - *text on it is white or near-black, whichever contrasts more (`text-on-accent`, the new `--onAccent`);*
    - *as text, an icon or a focus ring (`--accentT`), it is darkened toward black (light theme) or lightened toward white (dark theme)
      by steps of 5 %, until it reaches 4.5:1 on the theme's four surfaces and on its tint.
      `#1d4ed8` stays as it is in the light theme and becomes `#6c8ce6` in the dark one;
      `#f59e0b` becomes `#935f07` in the light theme and stays as it is in the dark one;*
    - *the tint (behind the current page's link, the avatar) is the surface with 8 % of the accent in the light theme, 20 % in the dark one.*
  - *The default dark theme now writes near-black on its accent: white on `#3b82f6` reaches only 3.68:1, near-black 4.85:1.*
  - *Focus rings use `--accentT`: the base `:focus-visible`, and `focus-visible:outline-accent-text` in 12 places.
    A light accent itself doesn't reach 3:1 on the surfaces (WCAG 2.2, 1.4.11).*
  - *No hex colors left in components:*
    - *the landing page uses the `brand-navy`, `brand-blue` and `brand-violet` tokens, SGC's own colors, since there is no organization before sign-in.
      Its dot pattern is a class;*
    - *the SideBar's mark is the accent, and `Avatar` is the tint with the accent's text color;*
    - *the small buttons of the TopBar and the landing page (tour, language, theme) share `toolbarButton` (`components/toolbar.ts`),
      44 px, in the theme's colors.*
  - *Found on the way: the page had no background, so the dark theme showed white around its cards. `body` now takes `--bg` and `--text`.*
  - *Tests:*
    - *`lib/accent-palette.test.ts` (18) covers 4,096 accents across the color space:*
      - *the text color reaches 4.5:1 on every surface and tint in both themes, changes only when it must, and by no more than it needs to;*
      - *the text on the accent is the better of white and near-black, and reaches 4.5:1 on every accent the API accepts;*
    - *`styles.test.ts` (12) reads `styles.css`:*
      - *the palette's surfaces match the stylesheet, and `--text` is `nearBlack`;*
      - *the default accents meet the same rules;*
      - *`.tenant-accent` maps each variable, per theme, and the page and the focus ring use the right variables;*
      - *across every component and route: no raw hex color, `text-on-accent` on every `bg-accent`, and never the accent itself as text or outline;*
    - *`shell.test.tsx` has three more: the shell sets the palette, but not for an invalid accent or on the landing page.
      `settings.test.tsx` checks that a saved accent reaches the shell.*
  - *Mutation testing: 51 of 53 changes made a test fail. The two left change nothing that can be seen:*
    - *the fallback after the last 5 % step, which no accent reaches;*
    - *`>=` as `>` between white and near-black, where no `#rrggbb` accent ties.*
  - *Checked: `check`, `typecheck`, `test` (240 tests), `build` and `size` pass.
    Bundle: landing 115.2 KB (was 115.3), dashboard 126.3 KB (was 125.6), CSS 6.2 KB.*
  - *End to end with `dotnet run --project backend/src/Sgc.AppHost`, in headless Chromium over the DevTools protocol, 37 checks:*
    - *on the landing page: the brand gradient and dot pattern come from tokens, the heading is readable in both themes,
      the buttons are 44 px, and there is no tenant accent;*
    - *as `admin@demo.test`, with `#1d4ed8`, then `#f59e0b` saved through Settings, in both themes:*
      - *the page has the theme's background;*
      - *the SideBar's mark and the Save button are the accent, with the right text color;*
      - *the current page's link is in the palette's text color, at 4.5:1 or more on its tint, and so is the avatar;*
      - *a keyboard focus ring reaches 3:1 or more on every surface;*
      - *the TopBar's buttons are 44 px;*
    - *no console error. Screenshots at 1280 and 375 px;*
    - *the branding and the tour are left as they were.
      The admin's theme preference is now `light`, where it was unset: the API can set a theme but not unset one.*
- [x] **G8** i18n: every new string in `fr`, `ht`, `en`. HT strings drafted by an agent are listed in the PR under **"Creole review needed"**.

  *From C4: a backend test lists every error code (the `static readonly Error` fields of each module's `<Name>Errors`), the modules' validation codes
  (its `const string` fields) and `ValidationCodes`, then fails when `web/messages/{fr,ht,en}.json` lacks a message for one.
  G3 decides how a code maps to a message key.*

  *From E1: that test also needs the codes outside the modules' `<Name>Errors` classes. `tenancy.tenant.not_found` is defined in Shared.Infrastructure
  (`TenantResolutionMiddleware`) and now reaches the SPA, and so do the `http.<reason>` codes of the error handling (C4).*

  *From C6: and `csrf.header_missing` (`CsrfHeaderFilter`).*

  *From D3: `IdentityErrors` has `identity.user.deactivated`, `identity.user.not_found`, `identity.preferences.locale_not_supported`
  and `identity.preferences.theme_not_supported`.*

  *From D4: and `authorization.permission_missing` (`PermissionDeniedResultHandler`, Shared.Infrastructure).*

  *From E2: `TenancyErrors` has `tenancy.branding.concurrent_change` and `tenancy.branding.accent_color_low_contrast`.*

  *From G3: a code's key is `err_` and the code with its dots as underscores (`messageKey()` in `web/src/api/error-messages.ts`), so the test can work out
  each code's key. It can also check that no two codes give the same key. The web table lists the 19 codes above, `network.unreachable` (client only)
  included, and a web test keeps it and the three files in step. The `http.<reason>` codes are open-ended, one per status the framework sets:
  G3 has messages for `http.bad_request`, `http.not_found` and `http.internal_server_error`. Decide which others the test requires.
  Any code without a message shows `err_unknown`.*

  *Done (2026-12-11):*

  - *`ErrorMessagesTests` (`Sgc.ArchitectureTests`, 10 tests) finds the codes in the SGC assemblies:*
    - *every `static readonly Error` field, wherever it is: the modules' `<Name>Errors`, and Shared.Infrastructure's
      `tenancy.tenant.not_found`, `csrf.header_missing` and `authorization.permission_missing`;*
    - *the `const string` codes of the `<Name>Errors` classes and of `ValidationCodes`;*
    - *the codes of the statuses the framework sets that a user can meet, from `ErrorHandlingExtensions.DefaultCode`: 400, 404 and 500.
      A 401 sends the SPA to sign-in, and a 405 or a 415 comes only from a client bug: they show `err_unknown`.
      A feature that lets users meet another status (413 with uploads, 429 with rate limiting) adds it, with its messages.
      `Sgc.Shared.Infrastructure` now shows its internals to `Sgc.ArchitectureTests` for `DefaultCode`.*
  - *It fails when a code has no message in one of `web/messages/{fr,ht,en}.json`, when two codes share a key,
    and when an `err_` message has no code (besides `err_unknown` and the client's `network.unreachable`).*
  - *Two rules make sure no code escapes it, read from the IL with Mono.Cecil:*
    - *an `Error` is created only in a static field's initializer;*
    - *`ValidationErrors.Add` gets a constant code the test knows.*
  - *`web/src/messages.test.ts` (19 tests):*
    - *the three files have the same keys in the same order (French had `nav_audit` elsewhere), the same placeholders, and no blank message;*
    - *every key is used as `m.<key>`;*
    - *no component writes text of its own. It parses each `.tsx` with the TypeScript compiler, already a dev dependency, and finds JSX text,
      literal `aria-label`, `title`, `placeholder`, `alt` and the like, and strings or templates as an element's child.
      Only `SGC` and the logo's `S` are the same in every language.*
  - *Removed 56 messages the code didn't use, prototype leftovers (`nav_sops`, `c_approve`, `stats_*`, `cols_*`, `toast_*`…).
    The phases that need them write their own. 100 messages remain, all used. The bundle doesn't change, since the build already left them out.*
  - *Two sentences were fragments joined in JSX, whose word order can't change with the language. Each is now one message:*
    - *the tour's `tour_progress` ("Étape {step} sur {total}", with `formatNumber`) replaces `tour_step` and `tour_of`;*
    - *the footer's `footer_credit` ("Développé par {company} · © {year} · Tous droits réservés") replaces `footer_developedBy` and `footer_rights`.
      The company's name is no longer bold.*
  - *Removed `web/public/manifest.json` ("Create TanStack App Sample"), which nothing linked, and its two React logos.*
  - *A review of the whole SPA (the `i18n-reviewer` agent, then checked) found no other hardcoded text. Every date and number goes through `lib/format.ts`,
    and `<html lang>` follows the locale.*
  - *Mutation testing: 18 of 18 changes made a test fail:*
    - *in the message files: a key, a placeholder, a blank or padded message, an unused key;*
    - *in components: text, attributes, a string and a template;*
    - *in the error messages: missing or orphan ones, an `Error` in a property, a new code without messages,
      and a validation code that isn't a known constant.*
  - *Checked:*
    - *web: `check`, `typecheck`, `test` (259 tests), `build` and `size` pass (landing 115.2 KB, dashboard 126.3 KB, CSS 6.2 KB);*
    - *backend: `build` and `format` pass, `Sgc.ArchitectureTests` (51) and `Sgc.Shared.Tests` (289).*
- [x] **G9** Dev proxy: Vite proxies `/api`, `/bff`, `/signin-oidc`, `/signout-callback-oidc` to the Host URL injected by the AppHost (with a documented fallback).

  *From H1: the AppHost has no web resource yet, since the web app can't run before G1. Add it with G1 or here, with `WithReference` to the Host
  so that Vite gets the Host URL. If that takes an Aspire package for JavaScript apps, justify it in the PR (rule 7).*

  *From D1: keep Vite on port 3000 under the AppHost. It's the origin the Keycloak realm accepts redirects to (`http://localhost:3000/signin-oidc`).*

  *From D2: give the Host `Bff__PublicOrigin=http://localhost:3000` together with the web resource. Keycloak posts the code back (`form_post`),
  so Vite proxies `POST /signin-oidc` as well as `GET /signout-callback-oidc` and `/bff/*`.*

  *Done 2026-12-10, before G4 (the project owner): G4's guard needs `/bff/user` on the SPA's origin.*
  - *`vite.config.ts`: `server.proxy` forwards `/api/`, `/bff/`, `/signin-oidc` and `/signout-callback-oidc` to `SGC_HOST_URL`, or to
    `http://localhost:5180` (the Host's `http` launch profile) when Vite runs alone. It keeps the browser's `Host` header: the Host builds
    its redirect URIs from `Bff:PublicOrigin`. The target is the Host's HTTP endpoint, since the Host doesn't redirect to HTTPS, so Node
    needn't trust the development certificate.*
  - *AppHost: a `web` resource with Aspire's built-in `AddExecutable` (`npm run dev` in `web/`, `npm.cmd` on Windows), so no Aspire package
    for JavaScript apps (rule 7; `Aspire.Hosting.JavaScript`'s `AddViteApp` injects its own port and proxy, which port 3000 would have to undo).
    Its endpoint is `http://localhost:3000`, not proxied by Aspire; it has a health check on `/`, gets `SGC_HOST_URL` from the Host's `http`
    endpoint, and waits for the Host. The Host gets `Bff__PublicOrigin=http://localhost:3000`.*
  - *Tests: `web/vite.config.test.ts` (the four paths, the AppHost's URL, the fallback, the `Host` header). Mutation testing: 6 of 6 changes
    made a test fail.*
  - *Checked end to end with `dotnet run --project backend/src/Sgc.AppHost`, through `http://localhost:3000`:*
    - *`/bff/user` and the API answer the Host's 401 problem, and pages still come from Vite. The dashboard shows `web` running and healthy;*
    - *with `curl` and a cookie jar, as `admin@demo.test`: Keycloak's form_post comes back to `http://localhost:3000/signin-oidc`, the Host sets
      `__Host-sgc` and returns to `/en/dashboard`, then `/bff/user` and `GET /api/v1/tenant/branding` answer 200. `POST /bff/logout` returns Keycloak's
      end-session URL with `post_logout_redirect_uri=http://localhost:3000/signout-callback-oidc`, which comes back to `/`; then `/bff/user`
      answers 401, and signing in again shows Keycloak's login form;*
    - *the same in Chromium, driven over the DevTools protocol by a short Node script (no package): Chromium stores the `Secure` session cookie
      from `http://localhost`, the page's `fetch('/bff/user')` answers 200, sign-out lands on `/`, and no console error;*
    - *stopping the AppHost stops Vite and frees port 3000.*

### H. Local environment (Aspire)

- [x] **H1** AppHost resources:
  - Postgres (`pgvector/pgvector` image at PG 18, data volume, database `sgc`, init script `deploy/postgres/init/01-roles.sql` creating `sgc_migrator` and `sgc_app`);
  - Keycloak (realm import, data volume) and Mailpit;
  - MigrationService (`WaitFor` Postgres), Host (`WaitForCompletion` of migrations, references Keycloak), web (Vite, references Host).

  *From C3: row-level security is forced, so it applies to `sgc_migrator` as the table owner. Unless that role has `BYPASSRLS`,
  a data backfill in a migration sees no tenant rows. Decide which, and write it down in `backend.md`.*

  *From C5: until H1, `dotnet run --project backend/src/Sgc.AppHost` fails:
  - the migration service exits 1 without `ConnectionStrings:sgc`, so the Host, which waits for it, never starts;
  - the Host itself needs the database and the `wolverine` schema to start, because Wolverine connects at startup.*

  *Done 2026-12-07. Owner decisions: `sgc_migrator` has `BYPASSRLS` (written down in `backend.md`), and the grants to `sgc_app` moved here from H2.*
  - *Postgres:
    - `Aspire.Hosting.PostgreSQL` 17.0.1 (MIT) with the `pgvector/pgvector:0.8.7-pg18` image, the one `PostgresFixture` uses;
    - volume `sgc-postgres-data` on `/var/lib/postgresql`, where Postgres 18 keeps its data;
    - `deploy/postgres/init/01-roles.sql` creates both roles, and refuses to run without both passwords.*
  - *Passwords: the AppHost generates the two role passwords and Keycloak's admin password on the first run. It keeps them in its user secrets,
    so they keep matching the roles stored in the volume. The dashboard shows them under Parameters.*
  - *Grants: before it creates anything, the migration service sets Postgres default privileges (`DatabaseRoles.GrantAppRoleAsync`).
    Each schema, table and sequence that `sgc_migrator` creates gives `sgc_app` its rights at creation (`USAGE` only on sequences: `nextval`, not `setval`).
    A migration that takes rights back keeps them taken back (F1). Granting `ON ALL TABLES` after each run would have given them back.
    It revokes the defaults before granting them, so it sets exactly these rights over whatever an earlier version granted.*
  - *Because `sgc_migrator` bypasses row-level security, a plain view, a materialized view or a `SECURITY DEFINER` function it owns
    would show `sgc_app` every tenant's rows. `backend.md` requires `security_invoker` views and bans the other two; I2 checks it.*
  - *ADR-0004's extensions (`ltree`, `pg_trgm`, `unaccent`, `vector`) had no task. `deploy/postgres/init/02-extensions.sql` creates them as the superuser,
    since `sgc_migrator` can't create `vector`. They're here because init scripts only run on an empty volume: adding them later would mean deleting it.*
  - *`deploy/THIRD_PARTY.md` lists the containers and their licenses (ADR-0015).*
  - *Keycloak 26.8.2 and Mailpit v1.34.1 are plain containers, with HTTP health checks on `/health/ready` (management port) and `/readyz`.
    The Aspire Keycloak integration is still a preview, and Mailpit has no official one.
    Keycloak runs `start-dev --import-realm` with volume `sgc-keycloak-data`, and imports `deploy/keycloak/*-realm.json` (empty until D1).*
  - *The Host has an HTTP health check on `/health/live`. It references Keycloak's `http` endpoint without waiting for it:
    nothing in the Host calls Keycloak at startup.*
  - *The web resource isn't there: the web app can't run until G1. G1 adds it (see G9).*
  - *Checked by running the AppHost: every resource healthy, the `wolverine` schema owned by `sgc_migrator`, the Host connected as `sgc_app`.
    Checked again on the existing volumes, and on new ones. `DatabaseRolesTests` runs the init scripts and the grants in a container.
    `PostgresFixture`'s role is now named `sgc_app`, so that a migration naming it runs in the tests too.*
- [x] **H2** MigrationService: runs each module's migrations and Wolverine's storage schema as `sgc_migrator`, grants DML to `sgc_app`, seeds the dev tenant, then exits 0.

  *From C5:
  - The worker already calls `MessagingRegistration.CreateMessageStorageAsync`, which creates or updates the `wolverine` schema and is safe to run again.
    It exits 1 on failure.
  - `sgc_app` needs, as `OutboxTests` grants them:
    - `USAGE` on the `wolverine` schema;
    - `SELECT, INSERT, UPDATE, DELETE` on its tables, since Wolverine updates and deletes its own envelope rows;
    - `USAGE` on its sequences (H1 found that Wolverine never calls `setval`).
  - Wolverine's tables have no `tenant_id` column and no RLS. The tenant travels inside each serialized envelope.*

  *From H1: the Wolverine schema and the grants to `sgc_app` are done; what's left is the module migrations and the dev tenant.
  - Run the migrations after `DatabaseRoles.GrantAppRoleAsync`, which must stay first: default privileges only cover objects created after it.
  - Each `<schema>.__ef_migrations_history` gets `sgc_app`'s DML rights like any table, and the Host never needs them.
    After migrating a module, `REVOKE ALL ON <schema>.__ef_migrations_history FROM sgc_app`, with a test.*

  *Done 2026-12-07. No module has a context or a migration yet, so H2 built what they plug into. The `demo` tenant comes with E1, which owns the `Tenant` entity.*
  - *`DatabaseMigration.RunAsync` (Shared.Infrastructure) does what the worker used to do, in this order:
    1. the default privileges for `sgc_app`;
    2. Wolverine's storage;
    3. each module's migrations, in registration order (`AddModuleDbContext` registers the context's migrations);
    4. `REVOKE ALL` on every `__ef_migrations_history` from `sgc_app`, even when a module's migration failed
       (EF Core commits the history table before the migrations);
    5. in Development, every `IDevelopmentSeeder` (`AddDevelopmentSeeder<T>()`), each in a scope of its own.*
  - *The worker passes `seedDevelopmentData` from the environment, and exits 1 on any failure, a stopped run included.
    A launch profile sets Development for the migration service, as the Host's does.*
  - *Each module now has `Add<Name>Persistence` (DbContext and seeders only), which `Add<Name>Module` calls. The migration service calls only that,
    so it never builds the Host's services, hosted services or messaging as `sgc_migrator`. Architecture tests:
    - `EveryModule_IsRegisteredInTheMigrationService`;
    - `TheMigrationService_RegistersOnlyTheModulesPersistence`;
    - `TheMigrationService_NeverRegistersMessaging`.*
  - *`DatabaseMigrationTests` runs it as `sgc_migrator`, with two test modules (one with a migration), each test in a database of its own:
    - each module migrated, its tables usable by `sgc_app` under row-level security;
    - the history tables out of `sgc_app`'s reach, also after a module's migration fails;
    - a scope per seeder;
    - a second run changes nothing;
    - the seeders run after the migrations, and only when asked;
    - no connection string, no change.*
- [x] **H3** The Host connects as `sgc_app` **only** (verified by a test: `current_user = 'sgc_app'` and the role owns no tables).

  *From C3: the test also asserts `NOT rolsuper AND NOT rolbypassrls` for `sgc_app`; either one bypasses row-level security.*

  *From H1: `DatabaseRolesTests` already checks the roles the init script creates (`sgc_app` can't bypass row-level security and owns nothing).
  H3 still needs the Host side: the AppHost passes the Host a `sgc_app` connection string, and nothing should let it use another role.*

  *Done 2026-12-07. A test alone wouldn't stop a misconfigured deployment, so the Host checks its connection at startup and refuses to start.*
  - *`AddAppRoleCheck()` (Shared.Infrastructure), first in the Host's `Program.cs`: an `IHostedLifecycleService` whose `StartingAsync` runs
    before any hosted service starts, Wolverine and the web server included. It throws, without the connection string, when:
    - `current_user` isn't `sgc_app`;
    - the role, or a role it's a member of, is superuser or `BYPASSRLS` (a member can `SET ROLE`);
    - the role, or a role it's a member of, owns a schema, a table or anything else (an owner can turn row-level security off).*
  - *`AppRoleCheckTests` (6 tests, in the roles container):
    - `sgc_app` passes in a database the migrator built, and `current_user` is `sgc_app`;
    - the migrator, a superuser, an `sgc_app` that owns a table, and one that can become the migrator each fail;
    - a host with the check doesn't start any other service when the check fails, even one registered before it.*
  - *`HostTests.TheHost_ChecksItsDatabaseRole` (architecture) checks that the Host registers it.
    Checked by running the AppHost: the Host logs the check and starts.*

### I. Quality gates and CI

- [x] **I1 Architecture tests** (ArchUnitNET):
  - modules reference only other modules' Contracts (*done in B2*);
  - `Domain` namespaces don't depend on EF Core or ASP.NET Core;
  - module implementation types are internal (*done in B2*);
  - `*.Contracts` and `Sgc.Shared.*` projects don't depend on module implementations
    (*done: `Contracts_UseOnlyTheKernelAndOtherContracts_AndAuditContractsOnlyTheKernel` for Contracts. For `Sgc.Shared.*`, the project graph:
    every module references `Sgc.Shared.Infrastructure`, so a reference back would be a cycle, which the build refuses*);
  - `IgnoreQueryFilters` only in allow-listed types;
  - no banned packages from [ADR-0015](../adr/0015-dependency-licensing-policy.md) (MediatR, AutoMapper, MassTransit, FluentAssertions, Moq).

  *From C3: the `IgnoreQueryFilters` rule covers every overload, the named-filter one included. `Database.GetDbConnection()` is allow-listed the same way:
  a connection that EF Core doesn't open never gets `app.tenant_id`.*

  *From C4: in a module, `Error`'s factories (`Invalid`, `NotFound`, `Conflict`, `Forbidden`) are called only from its `<Name>Errors` class.
  Check it by reading the IL, like the clock rule.*

  *From C5:
  - The "implementation types are internal" rule already allows message handler adapters by shape (ADR-0019, `MessageHandlerAdapters`).
  - The rules exclude the `JasperFx.Generated` namespace, whose internal types the JasperFx source generator emits into every project that references Wolverine. New rules need the same exclusion.
  - Modules don't use Wolverine directly: `Module_DoesNotUseWolverineDirectly` keeps every `Wolverine.*` and `JasperFx.*` type, and `MessageTenantMiddleware`, out of module code.
  - Worth adding: modules don't call `CreateSavepoint` or `RollbackToSavepoint`. Rolling back to a savepoint doesn't drop the events saved after it (`backend.md`, Messaging).*

  *From H2: only `Sgc.MigrationService` calls `DatabaseMigration.RunAsync` and `MessagingRegistration.CreateMessageStorageAsync`
  (the Host never changes the schema). A Mono.Cecil rule, like `MigrationServiceTests`, can check it.*

  *From E1: ADR-0005 lists the global tables, but any module can call `IsGlobal()` and skip both tenancy layers. Allow only the known global types
  (`Tenant`, and Wolverine's two envelope types that `ModuleDbContext` maps), so that the next one is a deliberate change.*

  *From C8: add `DataProtectionKey` to that list (ADR-0020).*

  *Done 2026-12-11.*

  - *Earlier tasks wrote the first, third and fourth rules, and from the notes `Module_DoesNotUseWolverineDirectly` (C5), `DataProtectionTests` (C8),
    `MigrationServiceTests` (H2) and `ErrorMessagesTests` (G8).*
  - *This task adds, in `Sgc.ArchitectureTests`:*
    - *`DomainTests`:*
      - *a module's `Domain` uses neither EF Core, ASP.NET Core, nor `Sgc.Shared.Infrastructure`, which wraps them (the owner's decision on 2026-12-11);*
      - *a module creates its `Error`s only in its `Domain/<Name>Errors` class (C4).*
    - *`PersistenceTests`:*
      - *`IgnoreQueryFilters` (both overloads) and `Database.GetDbConnection()` only in allow-listed types. The list is empty;*
      - *no savepoints in modules: EF Core's, and also ADO.NET's (`DbTransaction.Save`, `Release`, `Rollback(name)`) or a `SAVEPOINT` in SQL (C5; the last two by the owner's decision);*
      - *no connection, data source or command of a module's own, Npgsql's or ADO.NET's, `IDbConnection` (Dapper's) included:
        it would never get `app.tenant_id` (the owner's decision);*
      - *only the known global tables: `Tenant`, `DataProtectionKey`, and Wolverine's two envelope types in every module (E1, C8).
        The test reads them from each module's model, built by its design-time factory without a database. An owned or derived type of a global entity
        in a table of its own counts too, since `TenancyModelRules` accepts it without `IsGlobal()`. An entry that's no longer global fails too.*
    - *`MigrationServiceTests.OnlyTheMigrationService_RunsDatabaseMigration` (H2).*
    - *`PackageTests`: none of ADR-0015's packages in a project's `packages.lock.json` (direct and transitive) or in `Directory.Packages.props`.
      The test bans them at every version, as `backend.md` does, and their families too (`MediatR.Contracts`, `Duende.*`; the owner's decision).
      Every project must have a lock file, or it would escape the scan.*
  - *Most of these rules find nothing in today's code, so a wrong type name would pass unseen. `Canaries/ForbiddenCode.cs` breaks each rule on purpose,
    and each rule's test must report it. Some canaries use the forbidden type only in an async method's body, or only in a lambda,
    where the compiler moves the code into types of its own. `Canaries/GlobalCanaryDbContext.cs` has an owned and a derived table of a global entity.
    Checked once more by adding a violation of each rule to the Audit module (and a banned package to the Host's lock file): each test failed and named the code.*
  - *Mono.Cecil reads the calls and string literals, as for the clock rule. `MethodCalls` now gives the type that a lambda's or an async method's code belongs to.
    ArchUnitNET checks the type dependencies: the canaries show that it sees those in async methods and lambdas.*
  - *Reviewed by `architecture-reviewer`, and its findings fixed. Not done, beyond the task:*
    - *EF Core's `Migrate`, `EnsureCreated` and `EnsureDeleted` outside the migration service: `sgc_app` owns nothing (H3), so they would fail at runtime;*
    - *the Domain rule could also ban `Npgsql` and `NpgsqlTypes`, once a type such as `NpgsqlTsVector` tempts a module (search, ADR-0011);*
    - *the savepoint and connection rules cover modules only, as the task says. Shared.Infrastructure opens connections of its own on purpose
      (`DatabaseRoles`, the health check).*
- [x] **I2 Integration tests** (WebApplicationFactory + Testcontainers Postgres + test auth handler):
  - tenant isolation through EF **and** raw SQL;
  - every `tenant_id` table has RLS forced plus a `tenant_isolation` policy (`pg_policies`);
    and no other permissive policy (*from C3*: Postgres ORs permissive policies, so another one would widen access);
  - every endpoint has authorization metadata (allow-list for health and BFF);
  - CSRF header required; 401 rather than redirect on `/api`;
  - branding update → audit entry appended → chain verifies; a tampered row → verify reports it.

  *From C4: the Host's error handling. An unknown route is a 404 problem with `http.not_found`, and an exception is a 500 without its details in Production
  (`WebApplicationFactory` defaults to Development, so set Production). `RequestValidationExtensions.FindUnvalidatedEndpoints` finds none of the Host's endpoints.*

  *From C5: the fixture creates the message storage (`MessagingRegistration.CreateMessageStorageAsync`) before the Host starts, or the Host refuses to start.
  `OutboxTests.StartAsync` shows the steps.*

  *From H3: the Host refuses to start unless it connects as `sgc_app`, owning nothing. Give the `WebApplicationFactory` the
  `PostgresFixture.AsAppRole(…)` connection string, and create the tables as another role, as the fixture's superuser already does.*

  *From H1: `sgc_migrator` bypasses row-level security, so the schema test also fails on:
  - a view in a module schema without `security_invoker=true` in `pg_class.reloptions`;
  - a materialized view that `sgc_app` can read;
  - a function owned by `sgc_migrator` with `prosecdef`.*

  *From D2: `AllowAnonymous()` counts as authorization metadata, so the test must treat an endpoint that has it (`IAllowAnonymous`) as needing an allow-list entry,
  or any future `AllowAnonymous()` passes silently. List `GET /bff/login` (a navigation that starts sign-in) and `POST /bff/logout`
  (anonymous so that a browser whose session already ended gets `/`; it requires `X-CSRF`). ADR-0007's list names only `/bff/login`, so the entry for
  `/bff/logout` carries its reason in the test.
  `GET /bff/user` has `RequireAuthorization()`. `/signin-oidc` and `/signout-callback-oidc` aren't endpoints: the authentication middleware answers them.
  Sign-in itself is tested against Keycloak (`BffAuthenticationTests`).*

  *From D4:
  - Every endpoint uses `RequirePermission` now, `GET /bff/user` and `PATCH /api/v1/me/preferences` included (owner decision under D3), so the test can require
    a `PermissionRequirement` in each endpoint's `AuthorizationPolicy` metadata, not just any authorization metadata. The allow-list: health, `GET /bff/login`,
    `POST /bff/logout`, and, from C6, `/openapi/v1.json` (outside Production) and `/scalar` (Development).
  - The test authentication handler gives the identity the role claim type `roles`, or `sgc-admin` doesn't count (`TemporaryPermissionResolver` uses `IsInRole`).*

  *From D5: the Host's build already refuses a permission outside the catalog (`PermissionAuthorization.FindUncataloguedPermissions`). The test needn't repeat it.*

  *From D3: `PATCH /api/v1/me/preferences` has `RequireAuthorization()` too. The test authentication handler issues `sgc:user_id` and `sgc:tenant_id`
  for a user that exists in the tenant, or the Identity endpoints answer 404 `identity.user.not_found`. `BffHost` (Identity tests) shows the services
  the Host needs: messaging, the Tenancy module and tenant resolution.*

  *From C8:
  - the fixture's database needs the Identity migrations, or every start of the Host logs that the key ring failed to load;
  - check that a key exists once the Host has started, that `KeyManagementOptions.XmlRepository` is the EF Core repository,
    and that the application discriminator is `sgc`.*

  *From C6: each build of the Host already refuses an `/api` endpoint outside `MapApiGroup`, request validators that never run, and an operation that binds a `TenantId`
  (`TryWriteApiDocumentAsync`). The served `/openapi/v1.json` equals the committed document; a test on the real Host can check both through the factory.*

  *From E1:
  - The Host's options validation needs `Tenancy:DefaultTenantSlug`, and every request but `/health/live` needs an active tenant with that slug.
    The fixture sets the slug and creates the tenant (`DatabaseMigration.RunAsync` with `seedDevelopmentData: true` does both through `DemoTenantSeeder`).
  - Test the real Host's pipeline: `/health/live` answers without a tenant, an unknown tenant gets `tenancy.tenant.not_found`,
    and `/signin-oidc` already has the tenant (D2). `TenancyModuleTests` and `ServiceDefaultsTests` only test copies of the pipeline.*

  *Done 2026-12-11.*

  - *Earlier tasks tested part of this on `ApiHost`, a copy of the Host's pipeline: tenant isolation through EF and raw SQL (`TenantIsolationTests`, C3);
    CSRF and 401 per endpoint (`BrandingTests`, `PreferencesTests`, `ListAuditEntriesTests`); a branding change appended to the audit log (`AuditFactTests`),
    and a tampered, edited or deleted entry reported (`VerifyAuditChainTests`); a security-invoker view that keeps the app role in its tenant (`DatabaseRolesTests`).
    `ApiHost` stays for each endpoint's own tests.*
  - *This task starts the real Host, `Program.cs` as it ships, with `Microsoft.AspNetCore.Mvc.Testing` 10.0.16 (the owner's decision on 2026-12-11).
    It's MIT, by Microsoft, about 150 KB with the `Microsoft.AspNetCore.TestHost` it brings, and only `Sgc.IntegrationTests` references it, so it never ships.
    It saves us building and starting `Program.cs` by hand.*
  - *`RealHost/HostFactory` prepares a new database as the migration service does, as `sgc_migrator`: Wolverine's storage, the migrations
    of every module the Host uses (found from the Host's references, so a new module needs no change), and the demo tenant (C5, E1). The Host connects as `sgc_app` (H3). The session cookie and OpenID Connect stay as the Identity module configures them.
    A request with the test headers is signed in by `TestAuthentication`, now beside `ApiHost` rather than inside it; any other request meets the real cookie scheme.*
  - *In `RealHost/`:*
    - *`HostPipelineTests`:*
      - *a request is for the configured tenant;*
      - *without its tenant, the health endpoints answer, and every other endpoint, `POST /signin-oidc` and an unknown route get 404
        `tenancy.tenant.not_found`, so sign-in always has the tenant (E1, D2);*
      - *without a session, every endpoint that requires a permission answers 401, never a redirect;*
      - *every `/api` endpoint, and every other endpoint that changes state (`POST /bff/logout`), refuses a request without `X-CSRF`
        (403 `csrf.header_missing`);*
      - *in Production, an unknown route is a 404 `http.not_found` and an exception a 500 `http.internal_server_error` without its message (C4).
        Neither the OpenAPI document nor Scalar is served (C6).*
    - *`EndpointAuthorizationTests`:*
      - *every endpoint has a `PermissionRequirement` and no `AllowAnonymous()`, except the allow-list, each entry with its reason (D2, D4):
        the health endpoints, `GET /bff/login`, `POST /bff/logout`, the OpenAPI document, and Scalar. Scalar's entry is a prefix, `GET /scalar/`,
        because it serves its own assets (four endpoints today). An entry that matches nothing fails too;*
      - *`FindUnvalidatedEndpoints` finds none of the Host's endpoints, and an invalid branding change gets 400 `validation.failed`,
        which shows the validators are registered (C4).*
    - *`HostServicesTests`:*
      - *Data Protection keeps its keys through the EF Core repository in `identity.data_protection_keys`, under the name `sgc`,
        and the started Host has made its key (C8);*
      - *the `/openapi/v1.json` served in Development equals the `backend/artifacts/openapi/v1.json` that the build writes in Production (C6).
        The build rewrites that file first, so whether it's committed is I5's drift job.*
    - *`AuditFlowTests`: a first sign-in, through the Identity module's `SignInUser`, and a branding change on the real Host are in the audit log,
      newest first, with their actor, and the chain verifies.
      A row changed behind the application's back, past the append-only trigger as a superuser could, breaks the chain at that entry (`hash_mismatch`).*
  - *`Persistence/SchemaSecurityTests` migrates every module and reads Postgres' catalog:*
    - *every table with a `tenant_id` has row-level security enabled and forced, and `tenant_isolation` as `EnableTenantRls` writes it, for every command
      and role, with no other permissive policy (C3). The test compares each policy with the one Postgres stores for a reference table that `EnableTenantRls`
      secured, so a predicate such as `… OR true` fails;*
    - *nothing runs with `sgc_migrator`'s rights: no view without `security_invoker`, no materialized view that `sgc_app` can read,
      no `SECURITY DEFINER` function of `sgc_migrator`'s (H1);*
    - *a canary schema breaks each check, each check must report it with its reason, and a table secured by `EnableTenantRls`
      (with or without a restrictive policy) must pass.*
  - *Checked by breaking each rule in the Host's code, one at a time. Each broke the test that guards it:*
    - *a permission removed from an endpoint, and `AllowAnonymous()` added to one;*
    - *the request validators or the CSRF filter left off the API groups. The Host's build refuses both first (`TryWriteApiDocumentAsync`),
      so these tests are the second check; they were tried with that build step off;*
    - *a module's validators left unregistered, and `RequireCsrfHeader()` taken off `POST /bff/logout`;*
    - *the cookie redirecting to sign-in;*
    - *the exception handler off in Production, and the OpenAPI document served there;*
    - *`/bff` let through without a tenant;*
    - *Data Protection's name changed, and its key store removed;*
    - *row-level security not forced;*
    - *the written OpenAPI document changed.*
  - *Reviewed by `architecture-reviewer`, and its findings fixed. Not done:*
    - *the Host's logs aren't shown when a real-Host test fails (`HostFactory` removes the log providers, as `ApiHost` does). Add a provider that writes
      warnings to the test's output when one is hard to diagnose;*
    - *[ADR-0007](../adr/0007-authorization-scoped-rbac-positions.md)'s list of endpoints without a permission names `/health*`, `/bff/login` and the
      OpenID Connect callbacks. The test also allows `POST /bff/logout` (D2) and, outside Production, the OpenAPI document and Scalar (C6), each with its reason.
      Resolved the same day by [ADR-0024](../adr/0024-endpoints-without-a-permission.md), which amends ADR-0007: the conditions for an endpoint without a permission,
      with the list kept in `EndpointAuthorizationTests`.*

- [x] **I3 Unit tests:** canonical JSON golden files, hash chain, branding validation (contrast).

  *Done by earlier tasks (checked 2026-12-11): `CanonicalJsonTests`, `AuditChainTests`, and `AuditChainGoldenTests` with `Golden/entries.jsonl`
  and `Golden/chain.txt` (F3, `Sgc.Modules.Audit.Tests`); `AccentColorRuleTests` (E2, `Sgc.Modules.Tenancy.Tests`).*
- [x] **I4 Web tests:** API client (CSRF header, 401 redirect, ProblemDetails mapping) and the branding form (validation, read-only state).

  *From G3: the API client part is done (`web/src/api/*.test.ts`). The branding form's tests come with G6.*

  *Done by earlier tasks (checked 2026-12-11):*

  - *`web/src/api/client.test.ts` (G3): `X-CSRF` on every call, a 401 signs in again once, a problem becomes an `ApiError` with its code,
    and a response that isn't a problem becomes `http.error`;*
  - *`features/branding/settings.test.tsx` and `schemas.test.ts` (G6): the API's rules before sending, field codes next to their fields,
    and the read-only form without the permission.*
- [x] **I5 GitHub Actions** (path-filtered):
  - `backend.yml`: `dotnet tool restore` (the AppHost builds with the pinned Aspire CLI), restore in locked mode, build, test.
    Set `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` and `DOTNET_CLI_TELEMETRY_OPTOUT=1`;
  - `web.yml`: `npm ci`, check, typecheck, test, build, then `npm run size` (the frontend budget, G2);
  - API drift job: build the backend, run `api:gen`, then `git diff --exit-code`;
  - ~~`container.yml`: build the image.~~ *Moved to I6, which writes the Dockerfile it builds (the owner's decision, 2026-12-11).*

  *From C6: the backend build rewrites the committed `backend/artifacts/openapi/v1.json`, so the drift job's `git diff` also catches an API change whose document wasn't committed.
  Run the job on a fresh checkout, or build with `--no-incremental`: with cached `bin`/`obj`, the build can skip writing the document.*

  *From G3: `api:gen` (in `web/`, after `npm ci`) writes `web/src/api/schema.d.ts`, the same file on every run, so the job's `git diff` covers both files.*

  *Also from G3: `typecheck` needs `web/src/paraglide/`, which is gitignored and written only by Vite's Paraglide plugin (in `dev`, `build` and `test`).
  On a fresh checkout, run `test` or `build` before `typecheck`, or compile the messages first.*

  *Done 2026-12-11.*

  - *One workflow, `.github/workflows/ci.yml`, instead of `backend.yml` and `web.yml` (the owner's decision).
    A workflow skipped by a path filter never reports, so a check it owns would hold up every pull request outside its paths, docs-only ones included.
    Here a `changes` job reads the files a pull request changes (`git diff` against the merge commit's first parent, so no third-party action),
    and each job runs only for its area. A job skipped by its condition counts as passing. A push to `main` runs every job.*
  - *The jobs:*
    - *`changes`: the backend is `backend/`, `deploy/` (the integration tests read the Keycloak realm and the Postgres roles there), `global.json`
      and `.config/dotnet-tools.json`; the web app is `web/`. A change to `.github/workflows/` counts as both;*
    - *`backend`: the SDK from `global.json` (ADR-0017), `dotnet tool restore`, restore (locked, since `Directory.Build.props` turns locked mode on when `CI` is true),
      build (warnings are errors), `dotnet format --verify-no-changes` (CLAUDE.md's gate, beyond the spec: it catches import order, which the build doesn't),
      then every test, the Testcontainers ones on the runner's Docker. The telemetry opt-outs are set for the whole workflow;*
    - *`web`, on Node 24, the README's minimum: `npm ci`, check, test, typecheck (after the tests, which write `src/paraglide/`), build, size;*
    - *`api-drift`, for either area: a fresh build of the Host writes the OpenAPI document, `api:gen` writes the client,
      and `git diff --exit-code` on both must find nothing. The error says what to run and commit;*
    - *`ci`: fails when a job failed or was cancelled. It's the only check `main` needs, so a job added later (I6's `container`) needs no settings change.*
  - *Read-only permissions, no credentials kept by the checkout, cancellation of a pull request's older run, NuGet and npm caches keyed on the lock files,
    and a time limit on each job. GitHub's own actions only, MIT, pinned by commit: `actions/checkout` v7.0.1, `actions/setup-dotnet` v6.1.0, `actions/setup-node` v7.2.0.*
  - *setup-dotnet turns `rollForward: latestFeature` into the newest 10.0 SDK, as the CLI does locally: 10.0.405 on 2026-12-11, the development machine's.
    That's ADR-0017's CI follow-up, done; the accepted ADR's text stays as it is.*
  - *First run on this pull request: every job passed. Backend in about 3 minutes (944 tests), web in about 40 seconds, API drift in about 50.*
  - *Checked on a throwaway draft pull request (#47, closed, its branch deleted), based on this branch so that it held only the breaks:*
    - *a failing test, a Biome formatting error and a hand-edited `schema.d.ts`: the backend failed at the tests, the web at `npm run check`,
      the API drift at its diff, and `ci` failed;*
    - *misordered usings, which the build accepts: the backend failed at `dotnet format`, the web was skipped, the API drift passed, and `ci` failed;*
    - *a docs-only change: every job was skipped, and `ci` passed.*
  - *`main` requires the `ci` check once this is merged, and no review, since the owner merges their own pull requests (ADR-0018's follow-up; the owner's decision).*
- [x] **I6** `Dockerfile`, multi-stage: build the web app → `dotnet publish` the Host with the SPA in `wwwroot` → `aspnet:10.0` runtime image, non-root user, health check.

  *From I5: the image's CI moved here. Add a `container` job to `.github/workflows/ci.yml` that builds the image, under the same `changes` conditions
  (the backend, the web app, the Dockerfile), and add it to the `ci` job's `needs`, so that `main`'s required check covers it.*

  *From C5 ([ADR-0019](../adr/0019-message-handlers-public-adapters-runtime-codegen.md)):
  - Wolverine compiles a handler's generated code with Roslyn the first time a message of that type arrives. Measure that delay and the memory it costs in the image.
  - Consider pre-generated code (`codegen write`, committed, with a CI drift check, and `TypeLoadMode.Static`).
  - `WolverineFx.EntityFrameworkCore` declares EF Core Design, Roslyn's workspace packages and MSBuild tasks, which nothing loads at runtime.
    Check whether they reach the published output, and leave them out (`PrunePackageReference` or `ExcludeAssets`) if the tests still pass.
  - Weasel brings `NetTopologySuite` 2.5.0 and `Npgsql.NetTopologySuite` 9.0.4 (built for Npgsql 9, next to Npgsql 10), which SGC doesn't use. Prune them too.*

  *From D2: `Microsoft.AspNetCore.Authentication.OpenIdConnect` and `Microsoft.IdentityModel.*` (about 2.3 MB) reach the migration service's output too, through the Identity module.*

  *From C6: `Microsoft.AspNetCore.OpenApi`, `Microsoft.OpenApi` and `Scalar.AspNetCore` (about 2.7 MB) reach the migration service's output through Shared.Infrastructure,
  though it serves no HTTP. Prune them from its image, or move the OpenAPI code (`AddApi`, `MapApiDocumentation`, the export and the transformers) into the Host.*

  *From G1 and G2: `public/theme-init.js` isn't fingerprinted, so serve it without long-lived caching, like `index.html`.
  `dist/.vite/manifest.json` is only for `npm run size`: leave it out of `wwwroot`.*

  *From G9: in production the Host serves the SPA itself, so there's no proxy, and `Bff:PublicOrigin` stays unset unless a reverse proxy
  puts the app on another origin than the Host's.*

  *From I2: serving the SPA (`MapStaticAssets`, a fallback to `index.html`) adds endpoints without a permission, so `EndpointAuthorizationTests` fails
  until its allow-list has an entry for them, with the reason. Make it a prefix or a predicate, as Scalar's is, since the assets' names change with each build.
  [ADR-0024](../adr/0024-endpoints-without-a-permission.md) allows it, as long as the entry matches the built files only, never `/api` or `/bff`.*

  *Progress, 2026-12-11: PR 1 of 2, the Host serves the SPA (`UseWebApp`, Shared.Infrastructure `Http`). PR 2 adds the image and ticks this task.
  - It serves nothing unless its web root holds `index.html`. So in development, where Vite serves the SPA, and in the build's OpenAPI step, nothing changes.
  - `MapStaticAssets` serves the built files with Brotli or gzip and an ETag. `assets/` are cached for a year (`immutable`), through a convention:
    `MapStaticAssets` caches for good only its own fingerprinted copies, which the SPA never requests. `index.html` and `theme-init.js` are revalidated
    (`no-cache`). `favicon.ico` keeps the framework's `max-age=3600, must-revalidate`.
  - A middleware after routing serves `index.html` to a GET or HEAD that no endpoint matched, outside `/api`, `/bff` and `/health`, for a path without a file extension.
    So a health check at a wrong path stays a 404 rather than passing on the page's 200. A deep link whose last segment has a dot (`/fr/users/jean.dupont`)
    would count as a file: no route has one yet.
    Not `MapFallbackToFile`, as ADR-0012 said ([ADR-0025](../adr/0025-spa-pages-served-by-a-middleware.md)): routing checks methods before route constraints,
    so a fallback limited to GET answered 405 to a POST on any unknown path, and one that takes every method turned a known route's 405 into a 404.
    Both measured on a publish; `WebAppTests` checks the 404s and the 405s.
  - Run from a build rather than a publish, `MapStaticAssets` would also add a fallback limited to GET, for files added to `wwwroot` since.
    The Host turns that off (`ReloadStaticAssetsAtRuntime`), so a build serves like a publish.
  - The allow-list has no entry for the pages, which a middleware serves, and a predicate for the built files' endpoints (`StaticAssetDescriptor`,
    outside `/api`, `/bff` and `/_content`, where a package's own files would be). A build without `wwwroot` lists no files, so the test sees them
    only where someone built the Host with an SPA in it.
  - For PR 2, since no test reads a real publish's list of files yet:
    - the `container` job reads the publish's `Sgc.Host.staticwebassets.endpoints.json` and fails on a route under `api/`, `bff/` or `_content/`;
    - the smoke test checks that `/` serves the SPA, that an `assets/` file is `immutable` and that `theme-init.js` is `no-cache`;
    - if the Dockerfile fills `wwwroot` before the build that writes the OpenAPI document, check that `v1.json` doesn't change.*

  *Done 2026-12-11 (PR 2 of 2).*

  - *The root `Dockerfile` builds two images: `sgc`, the Host with the SPA in `wwwroot`, and `sgc-migrations`, the migration service, run once per release
    before the Host (the owner's decision). One build in four stages:*
    - *the web app on `node:24.24.0-bookworm-slim`: `npm ci --ignore-scripts` (no package the build uses has an install script), `npm run build`, without `dist/.vite`;*
    - *the backend on `sdk:10.0.405-noble`: the SPA copied into `wwwroot`, then a locked restore and the publish in one step, which lists, compresses
      and tags each file for `MapStaticAssets`. One step, because the packages live only in BuildKit's cache, which it may empty between builds;*
    - *both images on `aspnet:10.0.16-noble-chiseled`, with SGC's `LICENSE` in `/app`. Every base image is pinned by version and digest.*

    *The build stages run on the builder's platform, and the output has no native code, so an arm64 image needs no emulation.*
  - *Ubuntu chiseled has no shell and no package manager, and runs as the non-root user `app` (1654); the files belong to root.
    It has no ICU or time zone data: .NET runs with invariant globalization, which the backend already assumes (the invariant culture, instants in UTC).
    It has no Kerberos library either, so the image sets `PGGSSENCMODE=disable`: otherwise Npgsql's offer of GSS encryption logs an error at the first connection.*
  - *The health check is the Host itself (the owner's decision). `HEALTHCHECK` runs `dotnet Sgc.Host.dll --health-check` (`HealthCheckCommand`, ServiceDefaults),
    which Program.cs handles before building anything. It asks `http://127.0.0.1/health/live` on the first port of `ASPNETCORE_HTTP_PORTS` (8080), never through a proxy,
    and exits with 0 on a 200, 1 otherwise. Docker runs it every 2 seconds while the Host starts, then every 30.
    An install that restricts `AllowedHosts` keeps `127.0.0.1` in it: host filtering runs before the health endpoints.*
  - *`Directory.Build.props` trims the published output, in every project, so that the tests run on the same packages:*
    - *`PrunePackageReference` removes EF Core Design and the `Microsoft.CodeAnalysis` bundle, which WolverineFx.EntityFrameworkCore and JasperFx.RuntimeCompiler
      declare without loading. Roslyn's workspaces, Visual Basic, MSBuild, Humanizer, System.Composition and Newtonsoft.Json go with them.
      The modules keep EF Core Design for `dotnet ef`, by removing it from the list;*
    - *without Design, nothing raised EF Core Relational to 10.0.16 any more: Npgsql asks for 10.0.15, and the Host then failed to load it.
      `Directory.Packages.props` pins it;*
    - *`PackageTests` fails if the pruned packages come back in the Host or the migration service, or if Roslyn's C# compiler goes;*
    - *satellite assemblies only in `en`, `fr` and `ht` (twelve folders less), and no XML documentation;*
    - *NetTopologySuite stays: Weasel's type mapper loads its `Geometry` type in a static constructor, and 163 integration tests failed without it.*

    *Each publish went from 60 MB to 34 MB. The Host image is 162 MB unpacked (125 MB of base, 37 MB of SGC), about 71 MB to pull.*
  - *`.dockerignore` is an allow-list: `global.json`, `.editorconfig` (the analyzers' settings, which the build treats as errors), `LICENSE`,
    the backend's props and `src/`, and `web/`, without build output, installed packages or any secrets file (rule 9). The context is 2 MB.*
  - *`deploy/container/smoke-test.sh` starts Postgres with `deploy/postgres/init`, runs the migrations, then the Host in Production on a read-only file system
    (a tmpfs on `/tmp`), without any Linux capability and with `no-new-privileges`. The migrations run in Development, so that the seeders create the demo tenant: nothing else creates one yet (see Follow-ups).
    It checks:*
    - *both images run as a non-root user;*
    - *the publish's list of files has nothing under `api/`, `bff/` or `_content/`;*
    - *the image's health check passes, and `/health/ready` with the database;*
    - *pages get `index.html` with `no-cache`, an `assets/` file is `immutable` and Brotli-compressed, `theme-init.js` is `no-cache`;*
    - *an unknown `/api` route is a 404 `http.not_found`;*
    - *the Host logged no error.*

    *Three broken images made it fail: the migrations image in the Host's place, a port the mapping doesn't reach, and GSS encryption turned back on.*
  - *CI's `container` job builds both images and runs the smoke test when what the build reads changes: the backend, the web app, `deploy/`, `global.json`,
    `.editorconfig`, `LICENSE`, the `Dockerfile`, `.dockerignore` or the workflows. The `backend` job now runs for `.editorconfig` too.
    `ci` needs it, and the run's summary shows the image sizes. Nothing is pushed.*
  - *`v1.json` is the same when `wwwroot` holds the SPA: the image's publish writes the document after the SPA is in place, and its copy matched the committed one.*
  - *Measured in the image, with 2 CPUs and 1 GB, Keycloak, and two real sign-ins (in Development, since the development realm runs over HTTP),
    on a read-only file system, where Wolverine compiled its handler without writing anything:*
    - *ready 3.1 s after `docker run`, healthy at 5.2 s; 78 MiB idle, 84 MiB after serving a page;*
    - *the first audited event took 2.3 s from the sign-in to its append, while Wolverine compiled the handler; the second took 33 ms (1.3 s and 21 ms on 16 CPUs);*
    - *264 MiB after the first sign-in, which also starts the OpenID Connect client, and no more after the second.*

    *That doesn't call for pre-generated code yet (see Follow-ups).*
- [x] **I7** *(stretch)* License gate (NuGet and npm reports checked against ADR-0015). Playwright smoke test of the exit demo.

  *From G9: a short Node script drove the installed Chromium over the DevTools protocol (Node's built-in `WebSocket`) through sign-in and sign-out.
  Weigh that against adding Playwright (rule 7) for the smoke test.*

  *Progress, 2026-12-12: PR 1 of 2, the license gate. PR 2 adds the smoke test, with Playwright, and ticks this task (the owner's decisions).*

  - *[ADR-0026](../adr/0026-licenses-of-build-only-dependencies.md) settles what ADR-0015 left open: a package that never ships may also use MIT-0, CC0-1.0,
    BlueOak-1.0.0, Python-2.0 or CC-BY-4.0 (for data). Shipped means an npm package not marked `dev`, or a NuGet package in the lock file of a project
    the `Dockerfile` publishes (`Sgc.Host`, `Sgc.MigrationService`).*
  - *`web/scripts/check-licenses.mjs`, with no package:*
    - *`npm run licenses` reads `web/package-lock.json`, which holds each package's license and `dev` flag, so it needs no install;*
    - *`node web/scripts/check-licenses.mjs nuget` reads the backend's 18 lock files, then each package's `.nuspec` from the NuGet cache, so it runs after a restore;*
    - *it evaluates SPDX expressions (`OR`, `AND`, parentheses, `WITH`, `+`), and in GitHub Actions writes a table per ecosystem to the run's summary.*
  - *`deploy/license-waivers.json`, ADR-0015's file, holds three waivers, all for packages that declare no license expression: `@inlang/plugin-message-format`
    and `sqlite-wasm-kysely` (MIT LICENSE files), and `Fractions` (a BSD-2-Clause license file, through the AppHost's `KubernetesClient`).
    A waiver matches by name and declared license, or by name and version when the package declares none. A waiver that nothing uses fails the gate.*
  - *On 2026-12-12: npm, 305 packages (29 shipped), 303 allowed and 2 waived; NuGet, 238 packages (57 shipped), 237 allowed and 1 waived.*
  - *CI: a step in `backend` after the restore, with `setup-node` since the job had no Node, and one in `web` after `npm ci`.
    `changes` also runs `backend` for the script, and `web` for the waivers and the `Dockerfile`, which a test compares with the published projects.*
  - *Tests: `scripts/check-licenses.test.mjs`. Mutation testing: 22 of 23 changes made a test fail. The one left (`dev !== true` as `dev === undefined`)
    is equivalent, since npm never writes `dev: false`.*
  - *Checked with the real files: a waiver removed, a waiver that nothing uses, a shipped package turned GPL and a development one SSPL, a waiver without its ADR,
    and an empty NuGet cache each fail with a message that says what to do.*

  *Done 2026-12-12 (PR 2 of 2), the exit demo's smoke test.*

  - *Playwright rather than G9's DevTools script (the owner's decision): the demo types into React's inputs, switches languages, waits for the SPA
    after each step, and keeps a trace and screenshots of a failure, all of which a script of our own would have to do itself.
    `@playwright/test` 1.66.0 (Apache-2.0) is a development dependency: 3 packages, about 19 MB in `node_modules`, which the license gate counts as build-only.
    CI downloads no browser: it uses the Chrome on GitHub's runners. Locally, `npx playwright install chromium --only-shell` once.*
  - *`web/e2e/exit-demo.spec.ts`, run by `npm run e2e` against the stack that `dotnet run --project backend/src/Sgc.AppHost` starts, covers steps 2 to 7.
    Step 1 is starting the stack, and step 8 is CI:*
    - *2: the landing page offers Sign in;*
    - *3: the admin signs in on Keycloak's form, lands on the dashboard in French with the demo tenant's name, and the tour opens;*
    - *4: French, then English, then Creole (the button's order), each with its page title and welcome. No line of the page is another language's message
      where that message differs from this language's. Then the dark theme, saved;*
    - *5: a new display name and accent, saved: the side bar shows the name, and the shell the accent, at once;*
    - *6: the audit log lists the branding change, with its before → after, and a sign-in, once the outbox has delivered them. **Verify chain** reports the chain intact;*
    - *7: after signing out, the reader sees the branding read-only with no Save button, and the API answers 403 `authorization.permission_missing`.*
  - *A developer's stack keeps its data, so the test first sets the admin's preferences back to French, light and the tour not seen (`PATCH /api/v1/me/preferences`),
    and puts the branding back at the end, even after a failure. Each run signs the admin in three times and the reader once, and the audit log keeps those entries.*
  - *The tour wasn't a dialog for assistive technologies: the test's search by role found none. It now has `role="dialog"`, `aria-modal` and its step's title
    as its name, and the shell's test finds it by role. Its focus and Escape are in the Follow-ups.*
  - *What the first runs found:*
    - *after signing in, the shell loads the page again in the user's saved language, so the test waits for the shell before going on;*
    - *the setup and the clean-up call the API through Playwright's request client, with the browser's cookies, so that no navigation of the page interrupts them.*
  - *CI's `e2e` job (Exit demo) runs when the backend, the web app, `deploy/`, `global.json`, `.editorconfig`, the tool manifest or the workflows change, and `ci` needs it:*
    - *it starts the AppHost with its `http` launch profile, which also gives the Host its `http` profile, so no development certificate is needed;*
    - *it waits for the web app and for Keycloak, which the Host doesn't wait for, then runs the test in Chrome;*
    - *on a failure it keeps the report, the traces and the AppHost's log for 7 days (`actions/upload-artifact` v7.0.2, MIT, pinned by commit).*
  - *Locally, a run takes 10 to 13 seconds once Vite has compiled the pages, and runs in a row pass. Three regressions each made it fail at their step:
    a French label written into the side bar (step 4), the Save button shown to every user (7), and a tour that never opens by itself (3).*
  - *First CI run, on its pull request: every job passed. In the Exit demo job, the stack was ready 75 seconds after the AppHost started,
    the test took 15 seconds, and the job about 2 minutes, less than the backend job's 4.*

### J. Agent tooling

- [x] **J1** Update the `Commands` section of `CLAUDE.md` and the README's *Getting started* to the real commands. Remove the "before Phase 0" notes in both.

  *From C6: the backend build writes `backend/artifacts/openapi/v1.json`, and `api:gen` reads it. After an endpoint change, commit both the document and `schema.d.ts`.*

  *From I5: say that CI (`.github/workflows/ci.yml`) runs the same checks on every pull request, and that `ci` is the check `main` requires.*

  *From I6: the README's everyday commands list the image's build and its smoke test. Add them to `CLAUDE.md`'s Commands too.*

  *From I7: the license gate's commands, `npm run licenses` in `web/` and `node web/scripts/check-licenses.mjs nuget` after a restore,
  and the exit demo's test, `npm run e2e` in `web/` with the AppHost running (once per machine, `npx playwright install chromium --only-shell`).
  Next to rule 7's license check, name [ADR-0026](../adr/0026-licenses-of-build-only-dependencies.md) for development dependencies and `deploy/license-waivers.json`.*

  *Done 2026-12-12. Each command was run as `CLAUDE.md` and the README now write it:*

  - *`npm ci --prefix web`, then every web script: `check`, `test` (319 passed), `typecheck`, `build`, `size`, `licenses`, and `api:gen` after the backend build,
    which left `v1.json` and `schema.d.ts` unchanged. `typecheck` without `src/paraglide/` failed with 32 errors, as I5 found, so both files say to run `test`, `build` or `dev` first;*
  - *`dotnet build backend/Sgc.slnx` (0 errors, warnings being errors), `dotnet format --verify-no-changes`, `dotnet test` (990 passed), and the NuGet license check;*
  - *`dotnet ef migrations add` as written, on the Tenancy module: each module has a design-time factory, so it needs no startup project.
    The migration came out empty, so the model matches the migrations. It was removed afterwards;*
  - *already run by earlier tasks: `dotnet tool restore`, the AppHost and `npm run e2e` (I7, locally and in CI), the images' build and smoke test (I6, CI's container job on every backend change).*

  *Also changed:*

  - *`CLAUDE.md`'s status no longer says that the web app still has TanStack Start code (G1 removed it), and its layout is today's:
    `Sgc.ServiceDefaults`, the API document, `web/scripts/` and `web/e2e/`, the waivers, CI. TipTap is left out until Phase 2 adds it;*
  - *the README's Getting started section no longer says that the steps work only once Phase 0 is complete, and its layout loses the "(added in Phase 0)" notes;*
  - *`.claude/rules/web.md`: the license gate next to its license check, and what the Playwright test relies on.*
- [x] **J2** Add `PostToolUse` format hooks to `.claude/settings.json`: Biome for edited `web/**` files, `dotnet format whitespace --include <file>` for edited `.cs` files. Pipe-test them before committing.

  *Done 2026-12-12. One hook on `Edit|MultiEdit|Write` runs `.claude/hooks/format-edited-file.mjs`, which reads the edited path from the hook's JSON and picks the formatter:*

  - *a file under `web/`: `biome check --write --linter-enabled=false`, so format and import sorting, which `npm run check` would otherwise refuse.
    Not the linter's safe fixes: tried on a scratch file, `--write` turned a `let` into `const`, which breaks the next edit when that edit reassigns the variable.
    Biome's includes (`web/biome.json`) decide the files: `package.json`, with its 4-space indent, is left alone;*
  - *a `.cs` file under `backend/`: `dotnet format whitespace backend --folder --include <file>`. It gives the same result as with `Sgc.slnx`,
    from the same `.editorconfig`, in 1.8 seconds instead of 8.6, since it loads no project;*
  - *any other file, and a file outside the repository: nothing.*

  *In Node rather than a shell line with `jq`: the project already needs Node, `jq` isn't on every machine, and the path goes to the formatters as an argument, never through a shell.
  A file that doesn't parse yet, mid-change, stays as it is without a message; a missing formatter (Biome before `npm ci`, `dotnet` off the `PATH`) exits 1 with one line for the user.*

  *Pipe-tested with the hook's JSON on stdin: a web file and a `.cs` file each made untidy came back byte for byte, paths with spaces, `package.json`,
  `docs/vision.md`, a file outside the repository, a broken TypeScript and a broken C# file, no `file_path`, Biome and `dotnet` missing,
  and no `CLAUDE_PROJECT_DIR`. Then, in a Claude Code session, an Edit that put single quotes in `src/lib/format.ts` and one that doubled a space in a C# class declaration:
  the hook undid both, and Claude Code saw the change, so the next Edit doesn't fail on a stale file.*

  *Also changed: `CLAUDE.md`'s Agent tooling names the hook.*

## 5. Definition of done

- [x] The exit demo (§1) runs from a fresh clone following only the README.

  *Checked 2026-12-12. `main` (f9833bb) was cloned into an empty folder, then the README's three commands were run as written: `dotnet tool restore`,
  `npm ci --prefix web` and `dotnet run --project backend/src/Sgc.AppHost` (its default `https` profile). The stack answered after 27 seconds. Then:*

  - *step 1: the dashboard listed postgres, keycloak, mailpit, host and web as Running and Healthy, and migrations as Finished, exit code 0. `aspire describe` showed the same;*
  - *steps 2 to 7: `npm run e2e`, run from the clone, passed;*
  - *step 8: CI on `main` passed every job (run 48991210923).*

  *This machine kept its user secrets and its data volumes, and the clone reused them: the README warns that new secrets with old volumes fail.
  The run from nothing, with no secrets, empty volumes and no images, is CI's Exit demo job. It runs the same commands (with the `http` profile)
  on a new runner each time, and it has passed on every run since I7.*

  *In a terminal, `dotnet run` hands over to the Aspire CLI. The CLI prints the dashboard's link, as the README says, after a warning that the development
  certificate "may not be fully trusted": on Linux, OpenSSL needs `SSL_CERT_DIR`, but browsers trust the certificate, and Chromium opened the dashboard without
  a warning. The README now says so. Without a terminal (a redirected output) the CLI prints neither, only spinners.*

- [x] `dotnet build -warnaserror` and `dotnet test` pass. Web check, typecheck, test and build pass. CI is green.

  *Checked 2026-12-12 on `main` (f9833bb):*

  - *`dotnet build backend/Sgc.slnx -warnaserror` (0 warnings), `dotnet format --verify-no-changes`, and `dotnet test` (990 passed, none skipped);*
  - *in `web/`: `check`, `test` (319 passed), `typecheck`, `build`, `size` and `licenses` (308 npm packages, none refused);*
  - *CI: every run on `main` has passed since I5 added it, seven runs. Each runs every job.*

- [x] The tenant isolation, RLS coverage, endpoint authorization and audit chain tests exist and pass.

  *Checked 2026-12-12. All of them are among the 990 above:*

  - *tenant isolation: `TenantIsolationTests`, 13 tests. The query filter alone and row-level security alone each keep tenants apart. They also cover pooled connections,
    saves, `ExecuteUpdate` and `ExecuteDelete`, and work without a tenant;*
  - *RLS coverage: `SchemaSecurityTests` checks that every `tenant_id` table forces row-level security with `tenant_isolation` alone, and that nothing runs with the migrator's rights.
    `TenantRlsMigrationTests` checks what `EnableTenantRls` and `DisableTenantRls` write;*
  - *endpoint authorization: `EndpointAuthorizationTests`, on the real Host. Every endpoint requires a permission unless it's allow-listed, and runs its request validators;*
  - *audit chain: `AuditChainTests` and `AuditChainGoldenTests` cover the domain code and the golden files. `VerifyAuditChainTests` covers Postgres, the verify permission and the separation of tenants.*

- [x] No secrets in the repo (dev realm passwords are documented as dev-only). No package from ADR-0015's avoid list.

  *Checked 2026-12-12:*

  - *no file of a secret kind was ever committed: no `.env*`, key, certificate, `appsettings.*.local.json` or user secrets. `web/.npmrc` has only ever held `save-exact=true`;*
  - *a scan of the tracked files and of every line ever added found no private key or token (cloud, GitHub, Slack, API key, JWT).
    Its password-shaped hits are the dev realm's password, which the README and the e2e test call dev-only, psql variables in `01-roles.sql`, and form labels.
    The realm names the `sgc-web` client secret as `${SGC_WEB_CLIENT_SECRET}`, and the generated passwords stay in the AppHost's user secrets;*
  - *one finding in history: the prototype's seed script (`src/db/seed.ts`, committed 2026-05-24, reachable from the tag `prototype-ts`) wrote the password of
    its local admin account in clear. The repository is public, so that password is public. The rewrite doesn't use it;*
  - *no MediatR, AutoMapper, MassTransit, FluentAssertions, Moq or Duende package in any lock file or in `Directory.Packages.props`. `PackageTests` checks this too.*

- [x] Every new UI string exists in FR, HT and EN.

  *Checked 2026-12-12. `messages.test.ts` passes: the three files have the same 100 keys and the same placeholders, no message is blank, every key is used,
  and no component writes text of its own. No Haitian Creole message is a copy of the French or the English. The three messages alike in French and English
  are words spelled the same in both (Date, Action, Page). `index.html` holds only `SGC`, and `main.tsx` sets `<html lang>` to the active language.
  The backend has no user-facing text yet: emails come in Phase 1.*

- [x] `docs/phases/README.md` marks Phase 0 *Done*. Follow-ups below are triaged into the Phase 1 spec.

  *Checked 2026-12-12, with the [Phase 1 spec](01-organization-and-access.md). Its §2 lists the twelve follow-ups it takes, with the task for each:
  the seven marked Phase 1, and five more (a seeder's tenant, file uploads in an API group, the shared messages chunk, a title per page, the tour's focus).
  The others stay below: each names the phase or the event that takes it.*

## 6. Risks and mitigations

| Risk | Mitigation |
| --- | --- |
| OIDC redirects and cookies behind the Vite proxy in dev | `Bff:PublicOrigin` for redirect URIs. If Secure cookies misbehave on `http://localhost`, run Vite with a dev HTTPS certificate |
| Aspire Keycloak integration maturity | Fall back to a plain container resource with the same realm import |
| Wolverine wants to create its schema at startup under the app role | Disable auto-build in the Host and build it in the MigrationService as the migrator role |
| RLS forgotten on a new table | Schema coverage test (I2) and the `EnableTenantRls` helper. The `/new-module` skill reminds you |
| Scope creep into Phase 1 (roles UI, invitations) | The out-of-scope list in §2. Ideas go to Follow-ups |

## 7. Open questions

1. ~~Project license~~: decided (ADR-0016, AGPL-3.0-only core + commercial `ee/`). The CLA must be set up before the first outside contribution.
2. Code name `Sgc`: keep it, or rename before Phase 2 (cheap now, expensive later)?

## 8. Follow-ups

Items discovered during Phase 0 that belong to later phases.

- **Phase 5, `Host` tenancy mode:** after authentication, check the user's `sgc:tenant_id` claim against the resolved tenant and answer 403 on a mismatch (ADR-0005).
  In `Single` mode every user belongs to the one tenant, so Phase 0 doesn't need it. Also add verified custom domains to the `Host` strategy and restrict accepted host names.
  Until then `AddTenantResolution` refuses `Host` mode at startup; remove that check together with adding this one.
- **Phase 3, a module's own scheduled messages** (approval deadlines, effective dates, reminders; ADR-0010 timers).
  Wolverine handles only public message types, and the adapter rule (ADR-0019) accepts only `IIntegrationEvent` messages.
  Decide before the first timer whether these messages are public types in the module (and widen the rule) or something else.
  Scheduling one goes through the outbox too, so it must be stored in the business transaction like an event.
- **First phase that needs one, in-module domain events** (ADR-0010: dispatched after `SaveChanges` inside the module). C5 built only integration events.
- **Phase 5, dead-letter admin page** (ADR-0010): `wolverine.wolverine_dead_letters` holds the messages whose retries ran out. Nothing shows them yet.
  The table is global and holds every tenant's envelopes (ADR-0019), so the page shows each tenant only the envelopes that carry its tenant.
- **Phase 5, SaaS control plane: before the first event about a tenant other than the scope's, the tenant it concerns.** The outbox stamps the saving scope's tenant on every event,
  and in `Single` mode every request has the default tenant. So an event about another tenant's row of `tenancy.tenants` carries the admin's tenant, not the tenant it is about.
  That's harmless with one tenant, but in `Host` mode (Phase 5) a handler that seeds a new tenant's data would stamp the admin's tenant.
  E3's `TenantBrandingChanged` is about the request's own tenant, so it carries the right one: the decision waits for the control plane (project owner, 2026-12-09).
  Decide, probably in an ADR together with the tenant scope of cross-tenant background work (ADR-0005), whether such events go out without a tenant
  and carry the target `TenantId` in their payload.
- **Before the deploy work (compose, Helm), one migration service at a time.** EF Core's lock serializes each module's migrations,
  but two migration services starting together can still collide on the steps around them (default privileges, the history `REVOKE`, seeders),
  and the second exits 1. A session `pg_advisory_lock` around `DatabaseMigration.RunAsync` would serialize the whole run.
- **First phase that seeds tenant-owned development data (sample documents, positions), a seeder's tenant.**
  `IDevelopmentSeeder` runs without a tenant (H2), so EF Core refuses tenant-owned rows. Give such a seeder the tenant it seeds,
  through the same internal `TenantContext.Set` the message middleware uses.
- **Before the deploy work, Data Protection keys at rest (ADR-0020).** The keys that protect session cookies are stored unencrypted in `identity.data_protection_keys` (C8).
  Reading that table or a backup is enough to forge any cookie. Adding rows is enough to plant a key, revoke every key (everyone signed out),
  or store a row that stops the key ring from loading. Decide among: access control and encrypted backups; an encryption certificate that each deployment,
  on-premise included, provides and rotates (`ProtectKeysWithCertificate`); or a Host that only reads keys (`DisableAutomaticKeyGeneration`)
  while something else creates them. An encryptor would also turn the key XML that Data Protection logs at Debug into ciphertext.
- **Before the deploy work, two Data Protection precautions (ADR-0020).** On a new database, start one instance of the Host first: several instances
  starting on an empty key table can each create a key, and reject each other's cookies for up to a day. Never restore a production database
  into another environment without deleting its keys, or that copy can issue cookies that production accepts.
- **Before the deploy work, forwarded headers (ADR-0022).** The audit log records `HttpContext.Connection.RemoteIpAddress` (F2a), which is the proxy's address
  behind a reverse proxy. Configure forwarded headers, and accept them only from trusted proxies, or a client could write any address into the log.
- **Before the deploy work, health probes.** `/health/ready` is anonymous, and each call opens a database connection from the requests' pool.
  Limit the probes to an internal host or port (`RequireHost`), or cache the result for a few seconds (C7).
- **When a Wolverine feature needs it (sagas, conversation tracking), the conversation of events raised by a handler.** The outbox publishes through a fresh
  Wolverine context, so each event starts its own conversation; the trace still records which event led to which (C7).
  `MessageTenantMiddleware` receives the handled envelope: it could put the envelope's id in the scope, as it does the tenant, for the outbox to use.
- **Phase 2, file uploads in an API group.** An `IFormFile` or form endpoint in a `MapApiGroup` group fails with a 500: ASP.NET Core adds antiforgery metadata
  to form endpoints, and the Host has no antiforgery middleware. `X-CSRF: 1` is SGC's defence (ADR-0006), so such endpoints call `.DisableAntiforgery()`; decide it with the first upload.
- **When tenants get settings (Phase 1 or 5), session lifetimes per tenant.** ADR-0006 makes the 8-hour idle time and the 12-hour cap configurable per tenant.
  D2 reads them from the Host's settings (`Bff:SessionIdleTimeout`, `Bff:SessionAbsoluteTimeout`) for every tenant.
- **With the security headers, sign-out as a form POST.** `POST /bff/logout` returns Keycloak's end-session URL with the ID token in its query string (ADR-0021),
  so it can stay in the browser's history and in proxy logs. RP-Initiated Logout also accepts a form POST: the Host would return the endpoint and its parameters,
  and the SPA would submit a form, which needs `form-action` to allow Keycloak's origin in the CSP (ADR-0006).
- **Phase 1, invitations: who may sign in.** D3 creates every user that Keycloak signs in, while ADR-0006 rejects "a user who isn't invited/active in SGC".
  With invitations, sign-in finds the invited user and refuses anyone else.
- **Phase 1, deactivating a user: end their sessions.** A deactivated user is refused at sign-in (D3), but an open session lasts until it ends, up to 12 hours.
  Check the user's status on requests (cached), or keep a stamp in the session that deactivation changes.
- **Phase 1, Access module: permissions every user holds.** `identity.me.manage` belongs to every signed-in user whatever their roles (D3, D4).
  The Access module grants it to everyone, outside the tenant's roles, so that no role edit can lock a user out of their own account.
  E2's task says `GET /api/v1/tenant/branding` is for any authenticated user, which only the Phase 0 resolver's read permissions make true:
  decide whether `tenancy.branding.read` joins that list. The shell doesn't depend on it once D5 puts the tenant's branding in `GET /bff/user`.
- **Phase 1, Access module: tenant-wide settings need the permission at Tenant scope.** `RequirePermission` accepts a permission held in any scope (ADR-0007),
  and `PUT /api/v1/tenant/branding` has no resource check, so a role with `tenancy.branding.manage` assigned on one org unit would change the whole tenant's branding.
  Require a Tenant-scope assignment there, through a resource check or a catalog flag for tenant-wide permissions (`PHASE-1` marker in `UpdateBranding`).
  The same goes for the audit log (F4): its entries belong to no org unit, so an Auditor (ADR-0007) assigned on one unit would read and verify the whole tenant's log
  through `audit.read` and `audit.verify` (`PHASE-1` markers in `ListAuditEntries` and `VerifyChain`). Either both are Tenant-scope only, or entries get a scope,
  which would need an ADR.
- **Phase 1, Access module: the roles come from SGC.** Phase 0 reads `sgc-admin` from Keycloak's realm roles, for every tenant of the realm, and a change counts
  from the next sign-in. ADR-0007 keeps roles out of the identity provider; the Access module replaces `TemporaryPermissionResolver`.
- **Phase 1, Access module: the permissions summary in one pass.** `GET /bff/user` asks `IPermissionResolver` once per permission in the catalog (D5),
  which costs nothing in Phase 0. Once the resolver reads the Access module's tables, work out the user's effective permissions once per request,
  from ADR-0007's cached assignments, or give the resolver a method that lists them. Add the catalog's localized labels then (ADR-0007).
- **When tenants get settings, a user's language among the tenant's.** `PATCH /api/v1/me/preferences` accepts `fr`, `ht` or `en`, while a tenant
  may enable fewer (`Tenant.EnabledLocales`, E1).
- **Phase 5, with the Keycloak theme, the sign-in page's language.** Keycloak shows its pages in French by default (D1). `GET /bff/login` could pass the SPA's language
  as `ui_locales`, once Keycloak has a Haitian Creole translation.
- **Phase 5, on-premise: a hardened realm.** ADR-0006 plans a preconfigured realm export for on-premise. Start it from hardened settings
  (brute-force protection, a password policy, `sslRequired: all`, email verification), not from a copy of the development realm (D1), whose passwords are public.
- **When lost updates on settings matter, `If-Match`.** `PUT /api/v1/tenant/branding` refuses a save overtaken during the request (409, E2),
  but an administrator whose form was open while another saved still overwrites that change: the last save wins.
  An `ETag` on the GET and `If-Match` on the PUT would turn that into a 409 too.
- **Phase 5, the retention purge and the audit log's triggers.** The purge runs as `sgc_migrator` (ADR-0014), and F1's triggers refuse its `DELETE` too.
  Its procedure disables `entries_append_only` inside its own transaction (`ALTER TABLE audit.entries DISABLE TRIGGER …`, which the owner may run
  and a rollback undoes; it also holds back appends until the commit), deletes, writes the checkpoint entry, and enables the trigger again before committing.
  Verify (F3) then starts from the checkpoint: it expects a chain to start at `seq` 1 with the zero bytes, and would report the first kept entry as a `seq_gap`.
- **Before the on-premise release, the verify CLI (ADR-0014).** ADR-0014 plans a CLI command next to `GET /api/v1/audit/verify`, so that an auditor or an operator
  can check a chain without the web app. F3 built the endpoint only. The command reuses `AuditChain` and `CanonicalJson`, reads as a role that row-level security
  limits to the tenant, and has its own tests against the golden files.
- **When a tenant's log grows large, indexes for the audit log's filters (F4).** `GET /api/v1/audit/entries` walks the `(tenant_id, seq)` index from the newest entry
  and filters as it goes, which suits Phase 0's volumes. An action that is rare, or a date range far in the past, then reads many rows for one page.
  Measure with `EXPLAIN` on real volumes first. Likely fixes: an index on `(tenant_id, action, seq)`, and for dates, the range's `seq` bounds found first,
  since `occurred_at` follows `seq` closely.
- **When a tenant's log grows large, verification as a background job.** `GET /api/v1/audit/verify` reads the whole chain in one request, which suits Phase 0's volumes.
  For a large tenant, run it as a job that stores its result, and let the endpoint report the latest run.
- **Before the deploy work, an alert on dead-lettered audit facts.** A fact the audit log refuses (F2b) goes to `wolverine.wolverine_dead_letters`
  with an error log, and nothing else tells anyone: the action is missing from the log, while the chain still verifies.
  Alert on that log or on the table until the Phase 5 dead-letter page shows them.
- **Phase 5, on-premise: creating the one tenant outside Development.** The Host's `appsettings.json` sets `Tenancy:Mode=Single`,
  but only the Development seeder creates a tenant (E1). A production install that sets `Tenancy:DefaultTenantSlug` would answer every request
  with a 404 `tenancy.tenant.not_found`. The installer, or a step of the migration service, creates the tenant that the setting names, and audits it.
- **Phase 2, reading a document without the editor.** Most users read and acknowledge documents; few edit them. The read view renders the stored
  document JSON without loading TipTap and ProseMirror: TipTap's static renderer, or a short renderer of our own for the restricted schema (`CLAUDE.md` rule 7).
  The editor loads only on the edit route, and the xyflow canvas only on the designer route. This is how the heavy pages stay light without SSR (G1).
- **When the Host serves the SPA (I6, or a task of its own), security headers.** The Host sends none today: no Content Security Policy, HSTS,
  `X-Content-Type-Options: nosniff`, `frame-ancestors` or `Referrer-Policy`. The build has no inline script (`theme-init.js` is a file for that reason, G1),
  so a strict policy works: `script-src 'self'`, `connect-src 'self'`, `object-src 'none'`, `base-uri 'none'`, `frame-ancestors 'none'`,
  and `form-action` allowing Keycloak's origin for sign-out (see sign-out as a form POST above). Decide whether it needs an ADR.
- **With the security headers, the fonts served by the Host.** `styles.css` imports Plus Jakarta Sans and JetBrains Mono from `fonts.googleapis.com`.
  That fails on an on-premise install without internet access, makes the CSP allow Google's origins, sends users' IP addresses to Google,
  and blocks rendering outside the budget. Serve the woff2 files from `web/public` instead.
  G7 left them: they are about where files come from, not about colors, and the CSP is what makes them necessary.
- **When the audit log page gets filters, the filters and the page in the URL.** F4's endpoint filters by action and by date range; G6's page
  offers neither, since G6 didn't list them. With them, keep the filters and the current cursor in the route's search params, so that a filtered
  view survives a reload and can be shared. Today the page keeps its cursors in its state, and a reload goes back to the first page.
- **When `openapi-typescript` supports TypeScript 6, drop the `overrides` entry (G3).** Its 7.13.0 declares TypeScript `^5.x`, and `web/package.json`
  makes it use ours (6.0.3). CI's drift check (I5) and the type-check would catch bad output in the meantime.
- **When the shell nears its budget, the shared messages chunk (G4).** Paraglide compiles each message to its own module, but Rolldown gathers
  the messages that several routes use into one chunk (5.1 KB gzip at G4), and the landing page loads it with the tour's, the nav's and the error
  messages. Each phase's error codes add to it. Measure which messages the landing page needs, then split the chunk, through Rolldown's chunking
  options or by importing message modules directly.
  Measured at G6: the cause is the `m` namespace. Every message that any module reads through `m` is a member of one namespace object, so they all
  load together with the first page, the lazy pages' too: 98 messages, 20.6 KB minified, now in the entry chunk since `__root`'s not-found page reads `m`.
  Importing the audit pages' messages by name (`import { audit_caption } from "#/paraglide/messages"`) changed nothing while other modules still read `m`.
  Moving every module off `m` is the likely fix: measure it on the whole app before deciding.
- **When the shell gets its next pages, a title per page.** `index.html`'s `<title>SGC</title>` is the only title: every page has the same one,
  so a screen reader's user, and anyone with several tabs, can't tell pages apart (WCAG 2.2, 2.4.2). Give each route a title from a message,
  such as "Logs d'audit · SGC". Found by G8's review.
- **With the next shell work, the product tour's focus (I7).** The tour is now a modal dialog with a name, but it doesn't move the focus into itself,
  keep it there, or close on Escape, as WCAG 2.2 asks of a modal dialog (2.1.2, 2.4.3). `Modal` already does all three: build the tour on it.
- **With the product's branding, SGC's own favicon.** `web/public/favicon.ico` is still the React logo from the template.
  G8 removed the template's manifest and logos, which nothing linked. Add a web manifest only if the product wants to be installable.
- **Phase 1, CI's pinned actions.** `.github/workflows/ci.yml` pins GitHub's actions by commit (I5), so they get no fixes until someone updates them.
  Turn on Dependabot for `github-actions` only (`.github/dependabot.yml`, GitHub's own), or check the three releases at the start of each phase.
  The `Dockerfile`'s base images (I6) are pinned the same way, by version and digest: add Dependabot's `docker` ecosystem with it,
  since the runtime image's security fixes arrive as new digests.
- **Before SaaS scales to zero, or when handlers multiply, Wolverine's pre-generated code (C5, measured at I6).** Wolverine compiles each message type's handler
  at its first message after a start: 2.3 s on 2 CPUs, once per type and in the background, and Roslyn stays loaded with the memory it took.
  Pre-generate it (`codegen write`, committed, with a CI drift check, and `TypeLoadMode.Static`), then prune Roslyn from the images (9.7 MB).
- **The migration image's unused libraries (D2, C6, I6).** It carries Roslyn (9.7 MB, through `WolverineFx.RuntimeCompilation` in Shared.Infrastructure,
  though the migration service handles no message), the OpenID Connect client (1.1 MB, through the Identity module), and OpenAPI with Scalar (2.6 MB).
  A prune per project would fail at runtime while Shared.Infrastructure's code references them: move the OpenAPI code into the Host,
  and the runtime compilation behind a call that only the Host makes.
- **With the deployment tasks, publishing the images.** A registry, tags by version alongside the digest, amd64 and arm64 (the build stages already run
  on the builder's platform), an SBOM and provenance attestations, and signing. The images carry SGC's `LICENSE` but not yet the notices
  that the bundled MIT and Apache-2.0 packages require: generate a third-party notices file into `/app` from the license gate's shipped packages (I7, ADR-0026). TLS stays with a reverse proxy or Kestrel's configuration, with forwarded headers (above).
- **When the server formats for a language or a time zone, the `-chiseled-extra` image.** The image has no ICU or time zone data (I6). Emails and reports
  in a user's language, or dates in a tenant's time zone, need both: switch the runtime stage to `aspnet:…-noble-chiseled-extra`, which has them.
