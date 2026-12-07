# Phase 0: Foundations

- **Status:** In progress
- **Branches:** one per task from `main`, each merged through a pull request ([ADR-0018](../adr/0018-task-branches-merged-continuously.md)).
  A1–A5 and B1–B4 were merged together from `v2/foundations` (pull request #2).
- **Implements:** ADR-0002, 0003, 0004, 0005, 0006, 0010, 0012, 0014, 0015 (partially: the parts listed below)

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
    ├── Sgc.Shared.Tests/            # Kernel and Infrastructure unit tests (C1)
    ├── Sgc.IntegrationTests/        # Testcontainers Postgres, from C2 on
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
- [ ] **C5 Messaging** ([ADR-0010](../adr/0010-domain-events-outbox-wolverine.md)):
  - Wolverine with PostgreSQL durable storage (its own `wolverine` schema, **created by the migration service, not at host startup**) and EF Core transactional outbox;
  - the tenant id is propagated on envelopes and restored in handlers;
  - a `SaveChanges` interceptor publishes collected integration events to the outbox.

  *From C3:*
  - *register the outbox interceptor after the tenant interceptors, so the tenant guard has run before events are published;*
  - *a handler restores the tenant before its DbContext opens a connection, since `app.tenant_id` is set when the connection opens.
    `TenantContext.Set` is internal, so the code that restores it lives in Shared.Infrastructure;*
  - *Wolverine entities mapped into a module DbContext are global: configure them with `IsGlobal()`, or building the model fails.*
- [ ] **C6 API conventions:**
  - `/api/v1/{module}` route groups and an `X-CSRF: 1` requirement filter on `/api`;
  - OpenAPI document at `/openapi/v1.json`, also generated at build time to `backend/artifacts/openapi/v1.json` for the drift check;
  - Scalar UI in Development only;
  - responses declare types and ProblemDetails explicitly;
  - strongly-typed IDs (C1) serialize as a plain UUID string in JSON and in the OpenAPI schema, and bind from routes and query strings (`IParsable<TSelf>`).

  *From C4: the module route group helper applies `WithRequestValidation()` once, after the CSRF filter, so that a request without `X-CSRF` is refused before validation.
  Endpoints with a validator declare `.ProducesValidationProblem()`. The OpenAPI problem schemas declare the `code` member
  (and `errors` for `validation.failed`), so the generated client types them.*
- [ ] **C7 Observability:** ServiceDefaults with OpenTelemetry traces, metrics and logs (ASP.NET Core, HttpClient, Npgsql, Wolverine), `tenant.id` and `user.id` as attributes, and `/health/live` plus `/health/ready` (database check).
- [ ] **C8** Data Protection keys persisted to Postgres (in the `identity` schema).

**Acceptance:** covered by the integration tests in **I2**.

### D. Authentication and identity ([ADR-0006](../adr/0006-authentication-keycloak-oidc-bff.md))

- [ ] **D1** `deploy/keycloak/sgc-dev-realm.json`:
  - realm `sgc-dev`, **registration disabled**;
  - confidential client `sgc-web` (standard flow and PKCE S256), redirect URIs for the dev origins;
  - SMTP pointed at Mailpit;
  - users `admin@demo.test`, `author@demo.test`, `reader@demo.test` with dev-only passwords documented in the README.
- [ ] **D2** Host authentication: cookie (`__Host-sgc`, HttpOnly, Secure, SameSite=Lax, sliding 8 h, absolute 12 h) plus OpenID Connect.
  BFF endpoints `GET /bff/login`, `POST /bff/logout`, `GET /bff/user`. `/api/*` returns 401 instead of redirecting. Return URLs are validated as local.
  A configurable `Bff:PublicOrigin` is used for redirect URIs (dev: the Vite origin).
- [ ] **D3** Identity module:
  - `User` aggregate (tenant, issuer, subject, email, display name, locale, theme, tour completed, status, last sign-in);
  - JIT upsert in `OnTokenValidated`, keyed by (issuer, subject), which adds the `sgc:user_id` and `sgc:tenant_id` claims;
  - publishes `UserSignedIn` (audited);
  - `PATCH /api/v1/me/preferences` (locale, theme, tourCompleted).
- [ ] **D4** Temporary authorization scaffold:
  - `RequirePermission("…")` endpoint extension backed by an `IPermissionResolver`;
  - the Phase 0 implementation maps a Keycloak realm role `sgc-admin` to all permissions, and authenticated users to read permissions;
  - **mark it clearly with a `// PHASE-1: replace with Access module` comment.**

  *From C4: implement `RequirePermission` as authorization metadata (checked by the authorization middleware), not as an endpoint filter.
  The group's validation filter runs before an endpoint's own filters, so an unauthorized caller would get 400 with field codes instead of 403.*

**Acceptance:** sign-in and sign-out work through the Vite dev origin. `GET /api/v1/tenant/branding` without a cookie gives 401, and without `X-CSRF` gives 400 or 403.

### E. Tenancy module

- [ ] **E1** `Tenant` (global table `tenancy.tenants`): slug, display name, accent color, default locale, enabled locales, status.
  `Tenancy:Mode=Single`, `Tenancy:DefaultTenantSlug=demo`. The migration service seeds the `demo` tenant in Development.

  *From C3:*
  - *`Tenant` is configured with `IsGlobal()`;*
  - *keep the health endpoints (C7) out of tenant resolution, so liveness doesn't depend on the tenant directory;*
  - *turn on `ValidateScopes` and `ValidateOnBuild` in every environment, so a singleton that captures the scoped `TenantContext` fails at startup.*
- [ ] **E2** `GET /api/v1/tenant/branding` (any authenticated user) and `PUT /api/v1/tenant/branding` (permission `tenancy.branding.manage`).
  Validation: display name 2–80 characters. Accent color is a hex value with **WCAG contrast ≥ 4.5:1 against white or near-black text**; return a helpful error otherwise.
- [ ] **E3** Publish `TenantBrandingChanged { before, after }` (audited).

### F. Audit module ([ADR-0014](../adr/0014-tamper-evident-audit-log.md))

- [ ] **F1** `audit.entries` per the ADR:
  - unique `(tenant_id, seq)`, RLS enabled;
  - app role has `INSERT, SELECT` only, and a trigger blocks `UPDATE`/`DELETE`.
- [ ] **F2** `Audit.Contracts`: an `IAuditFact` shape (action, subject, data, actor, on-behalf-of, occurredAt). The handler appends with a per-tenant advisory lock and the hash chain.
- [ ] **F3** RFC 8785-style canonical JSON plus SHA-256 chaining, with **golden-file tests**. `GET /api/v1/audit/verify` (`audit.verify`) reports the first broken link.
- [ ] **F4** `GET /api/v1/audit/entries` (`audit.read`): keyset pagination on `seq`, `pageSize` ≤ 100, filters on action and date range.

### G. Web migration ([ADR-0012](../adr/0012-frontend-react-spa.md))

- [ ] **G1** Convert to a Vite SPA:
  - Vite with the React, TanStack Router, Tailwind and Paraglide plugins;
  - `index.html` and `main.tsx` (RouterProvider, QueryClientProvider, ThemeProvider);
  - keep Paraglide's URL-prefix strategy (FR default);
  - rewire the files that still import code deleted in A2: `theme.ts` (`createServerFn` → client-side theme persistence),
    `routes/index.tsx` and `SideBar.tsx` (better-auth client), `_main.tsx` and `_main/dashboard.tsx` (`getSession`, `markTourCompleted`).
    Stub what G4–G6 replace so the build is green;
  - delete the `_main/sops*` routes. The SOP list returns in Phase 2 against the new API; the prototype version stays at tag `prototype-ts`.
- [ ] **G2** Dependencies: remove the packages listed in ADR-0012 and **pin every version exactly**. Scripts: `dev`, `build`, `preview`, `check`, `lint`, `format`, `typecheck`, `test`, `api:gen`.
  Exclude the generated `src/paraglide/` from `biome.json` (181 of the 184 current `npm run check` errors come from it) and make `check` pass.
  Following `CLAUDE.md` rule 7, also remove the packages Phase 0 doesn't use:
  - `@xyflow/react` and `@tiptap/*`: no code uses them yet; they come back in the phases that need them;
  - `@tanstack/match-sorter-utils` (unused), `@tanstack/react-router-ssr-query` (SSR only);
  - `dotenv`, `tsx`, `@types/pg` (prototype server and seed only).
- [ ] **G3** API layer:
  - `src/api/schema.d.ts` (generated, committed);
  - `src/api/client.ts` (openapi-fetch, `X-CSRF`, ProblemDetails mapping, 401 → `/bff/login?returnUrl=`);
  - per-feature query hooks.

  *From C4: every problem has a `code`. A 400 with the code `validation.failed` has `errors`, which map each camelCase field to one code
  (`validation.required`, `validation.length`, `validation.range`, `validation.format`, or a module's own). The UI shows the message `messages/*.json` keeps for each code.
  Codes carry no arguments, since the form's zod schema knows the limits. A 400 can also be `http.bad_request` with no `errors` (malformed JSON, missing body).*
- [ ] **G4** Session:
  - `useCurrentUser()` on `/bff/user`; `_main` `beforeLoad` redirects anonymous users to the landing page `/`;
  - the landing page reuses the prototype's left panel with a **Sign in** button (no password form);
  - Sign out in the TopBar.
- [ ] **G5** Layout:
  - Sidebar and TopBar use the real user and tenant; product tour completion goes through `PATCH /me/preferences`;
  - the nav shows only *Dashboard*, *Audit*, *Settings* (other items come back with their phases).
- [ ] **G6** Pages:
  - Dashboard (welcome plus tenant name);
  - Settings → Branding (TanStack Form; read-only without permission);
  - Audit log (TanStack Table, server pagination, **Verify chain** button).
- [ ] **G7** Theming: tenant accent color as a CSS variable. Remove the hardcoded hex colors from the landing page (use tokens from `styles.css`).
- [ ] **G8** i18n: every new string in `fr`, `ht`, `en`. HT strings drafted by an agent are listed in the PR under **"Creole review needed"**.

  *From C4: a backend test lists every error code (the `static readonly Error` fields of each module's `<Name>Errors`), the modules' validation codes
  (its `const string` fields) and `ValidationCodes`, then fails when `web/messages/{fr,ht,en}.json` lacks a message for one.
  G3 decides how a code maps to a message key.*
- [ ] **G9** Dev proxy: Vite proxies `/api`, `/bff`, `/signin-oidc`, `/signout-callback-oidc` to the Host URL injected by the AppHost (with a documented fallback).

### H. Local environment (Aspire)

- [ ] **H1** AppHost resources:
  - Postgres (`pgvector/pgvector` image at PG 18, data volume, database `sgc`, init script `deploy/postgres/init/01-roles.sql` creating `sgc_migrator` and `sgc_app`);
  - Keycloak (realm import, data volume) and Mailpit;
  - MigrationService (`WaitFor` Postgres), Host (`WaitForCompletion` of migrations, references Keycloak), web (Vite, references Host).

  *From C3: row-level security is forced, so it applies to `sgc_migrator` as the table owner. Unless that role has `BYPASSRLS`,
  a data backfill in a migration sees no tenant rows. Decide which, and write it down in `backend.md`.*
- [ ] **H2** MigrationService: runs each module's migrations and Wolverine's storage schema as `sgc_migrator`, grants DML to `sgc_app`, seeds the dev tenant, then exits 0.
- [ ] **H3** The Host connects as `sgc_app` **only** (verified by a test: `current_user = 'sgc_app'` and the role owns no tables).

  *From C3: the test also asserts `NOT rolsuper AND NOT rolbypassrls` for `sgc_app`; either one bypasses row-level security.*

### I. Quality gates and CI

- [ ] **I1 Architecture tests** (ArchUnitNET):
  - modules reference only other modules' Contracts (*done in B2*);
  - `Domain` namespaces don't depend on EF Core or ASP.NET Core;
  - module implementation types are internal (*done in B2*);
  - `*.Contracts` and `Sgc.Shared.*` projects don't depend on module implementations;
  - `IgnoreQueryFilters` only in allow-listed types;
  - no banned packages from [ADR-0015](../adr/0015-dependency-licensing-policy.md) (MediatR, AutoMapper, MassTransit, FluentAssertions, Moq).

  *From C3: the `IgnoreQueryFilters` rule covers every overload, the named-filter one included. `Database.GetDbConnection()` is allow-listed the same way:
  a connection that EF Core doesn't open never gets `app.tenant_id`.*

  *From C4: in a module, `Error`'s factories (`Invalid`, `NotFound`, `Conflict`, `Forbidden`) are called only from its `<Name>Errors` class.
  Check it by reading the IL, like the clock rule.*
- [ ] **I2 Integration tests** (WebApplicationFactory + Testcontainers Postgres + test auth handler):
  - tenant isolation through EF **and** raw SQL;
  - every `tenant_id` table has RLS forced plus a `tenant_isolation` policy (`pg_policies`);
    and no other permissive policy (*from C3*: Postgres ORs permissive policies, so another one would widen access);
  - every endpoint has authorization metadata (allow-list for health and BFF);
  - CSRF header required; 401 rather than redirect on `/api`;
  - branding update → audit entry appended → chain verifies; a tampered row → verify reports it.

  *From C4: the Host's error handling. An unknown route is a 404 problem with `http.not_found`, and an exception is a 500 without its details in Production
  (`WebApplicationFactory` defaults to Development, so set Production). `RequestValidationExtensions.FindUnvalidatedEndpoints` finds none of the Host's endpoints.*
- [ ] **I3 Unit tests:** canonical JSON golden files, hash chain, branding validation (contrast).
- [ ] **I4 Web tests:** API client (CSRF header, 401 redirect, ProblemDetails mapping) and the branding form (validation, read-only state).
- [ ] **I5 GitHub Actions** (path-filtered):
  - `backend.yml`: `dotnet tool restore` (the AppHost builds with the pinned Aspire CLI), restore in locked mode, build, test.
    Set `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` and `DOTNET_CLI_TELEMETRY_OPTOUT=1`;
  - `web.yml`: `npm ci`, check, typecheck, test, build;
  - API drift job: build the backend, run `api:gen`, then `git diff --exit-code`;
  - `container.yml`: build the image.
- [ ] **I6** `Dockerfile`, multi-stage: build the web app → `dotnet publish` the Host with the SPA in `wwwroot` → `aspnet:10.0` runtime image, non-root user, health check.
- [ ] **I7** *(stretch)* License gate (NuGet and npm reports checked against ADR-0015). Playwright smoke test of the exit demo.

### J. Agent tooling

- [ ] **J1** Update the `Commands` section of `CLAUDE.md` and the README's *Getting started* to the real commands. Remove the "before Phase 0" notes in both.
- [ ] **J2** Add `PostToolUse` format hooks to `.claude/settings.json`: Biome for edited `web/**` files, `dotnet format whitespace --include <file>` for edited `.cs` files. Pipe-test them before committing.

## 5. Definition of done

- [ ] The exit demo (§1) runs from a fresh clone following only the README.
- [ ] `dotnet build -warnaserror` and `dotnet test` pass. Web check, typecheck, test and build pass. CI is green.
- [ ] The tenant isolation, RLS coverage, endpoint authorization and audit chain tests exist and pass.
- [ ] No secrets in the repo (dev realm passwords are documented as dev-only). No package from ADR-0015's avoid list.
- [ ] Every new UI string exists in FR, HT and EN.
- [ ] `docs/phases/README.md` marks Phase 0 *Done*. Follow-ups below are triaged into the Phase 1 spec.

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
