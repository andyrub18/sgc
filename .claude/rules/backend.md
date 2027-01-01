---
paths:
  - "backend/**"
---

# Backend conventions (.NET 10)

Binding context: ADR-0002 (modules), 0004 (Postgres), 0005 (tenancy), 0007 (authz), 0010 (outbox), 0014 (audit), 0015 (licenses), 0019 (message handlers), 0022 (audit facts), 0023 (audit canonical form), 0024 (endpoints without a permission), 0025 (serving the SPA), 0030 (published tenant locks).

## Module layout

```text
Modules/<Name>/Sgc.Modules.<Name>/
  Domain/            aggregates, value objects, domain events. No EF Core, ASP.NET Core or Shared.Infrastructure references (DomainTests)
  Features/<UseCase>/ one folder per use case: endpoint mapping, request/response records, validator, handler
                     (start as a single <UseCase>.cs; split into files once it passes ~150 lines).
                     A use case that reacts to an event also holds its <Event>Handler adapter (see Messaging),
                     except audited events, which the Audit module's AuditFactHandler handles (see Audit facts)
  Infrastructure/    <Name>DbContext, IEntityTypeConfiguration<T>, Migrations/, adapters
  <Name>Module.cs    public static Add<Name>Module(...), Add<Name>Persistence(...) (see Migrations) and Map<Name>Endpoints(...).
                     The only public type besides Contracts and message handler adapters (ADR-0019)
Modules/<Name>/Sgc.Modules.<Name>.Contracts/   references only the Kernel and other modules' Contracts, never in a cycle. Audit.Contracts
                     references only the Kernel: every Contracts project may implement its IAuditFact (ADR-0022). The ids that every module
                     uses, TenantId and UserId, are in the Kernel
  Events/            integration events: public sealed records, past tense (VersionBecameEffective)
  Queries/           in-process query interfaces for other modules (I<Name>Queries). A query on a global table takes the tenant
                     from ITenantContext, never as an argument (ITenancyQueries)
  <Name>Locks.cs     the names of the module's tenant locks that another module's transaction takes too, only when one does (AccessLocks; see Persistence)
  <Name>Permissions.cs  permission constants ("<module>.<resource>.<action>"), such as IdentityPermissions. Add<Name>Module
                     registers every one in the permission catalog with AddPermissions
```

## C# style

- File-scoped namespaces. `sealed` by default. `internal` for everything except Contracts, `<Name>Module.cs` and message handler adapters.
- Async all the way: `Async` suffix, `CancellationToken ct` as the last parameter, always passed down.
  Never `async void`, `.Result` or `.Wait()`.
- Records for DTOs and value objects. Strongly-typed IDs (`DocumentId`) for aggregate keys, generated with `Guid.CreateVersion7()`.
- Anchor a regular expression that checks a whole value with `\z`, not `$`: `$` also matches before a final line break, so `"DG\n"` would pass.
- Time comes from the injected `TimeProvider`. Never `DateTime.Now`/`UtcNow`. Use `DateOnly` for calendar dates (review due dates).
- Structured logging with message templates. Use `[LoggerMessage]` source generation on hot paths.
  **Never log document content, personal data or secrets.** Log ids.

## Domain

- Aggregates enforce their invariants: private setters, intention-revealing methods (`version.Submit(...)`), factory methods.
  A private parameterless constructor exists for EF only.
- Expected failures return `Result`/`Error` with a stable code (`documents.version.not_editable`). Exceptions are for bugs and infrastructure faults.
- Each module lists its errors in `Domain/<Name>Errors.cs`, an `internal static class <Name>Errors`:
  - a `public static readonly Error` field per expected failure, with fixed text as its description (the caller already knows the ids it sent);
  - a `public const string` per validation code of the module's own;
  - codes start with the module's name.

  Code returns these (`return DocumentsErrors.VersionNotEditable;`) and never builds an `Error` or a code anywhere else
  (`DomainTests`: a module calls `Error`'s factories only from its `<Name>Errors`).
  The list is where the codes are found: by the web app's translations, and by `ErrorMessagesTests` (`Sgc.ArchitectureTests`).
  That test fails when a code has no message in `web/messages/{fr,ht,en}.json`, when an `err_` message has no code,
  when an `Error` is created anywhere but a static field's initializer, and when `ValidationErrors.Add` gets a code that isn't a constant it knows.

  ```csharp
  internal static class DocumentsErrors
  {
      public static readonly Error VersionNotEditable = Error.Conflict("documents.version.not_editable", "Only a draft version can be edited.");

      public static readonly Error DocumentNotFound = Error.NotFound("documents.document.not_found", "The document doesn't exist.");

      public const string ReferenceFormat = "documents.document.reference_format"; // a validation code
  }
  ```

- Aggregates derive from `AggregateRoot` (Kernel) and raise integration events with `Raise(new VersionBecameEffective(…))` from their methods.
  Saving publishes them (see Messaging). In-module domain events (ADR-0010) have no dispatcher yet: the first phase that needs one adds it.
- Tenant-owned entities implement `ITenantOwned` (Kernel) with `public TenantId TenantId { get; private set; }`. Domain code never sets it:
  saving stamps the current tenant, and refuses an entity of another tenant or a changed tenant.
  The one exception is an entity whose hash covers its tenant, the audit log's `AuditEntry` (F3): its factory takes the tenant, which the caller reads
  from `ITenantContext`, and saving still refuses another tenant's.

## Endpoints

- Minimal APIs in groups made with `endpoints.MapApiGroup("<resource>")`: `/api/v1/<resource>`, such as `/api/v1/tenant` or `/api/v1/me`. Return `TypedResults`.
  - The group refuses a request without the header `X-CSRF: 1` (ADR-0006) with a 403 problem (`csrf.header_missing`), then runs the request validators,
    in that order, and tags the operations with the resource. Both are endpoint filters, so they run after binding: a request that doesn't bind gets 400 `http.bad_request`.
    Never map an `/api` endpoint outside such a group.
  - Strongly-typed ids bind from routes and query strings, and are UUID strings in JSON (also in collections and as dictionary keys) and in the OpenAPI document.
    Ids are read in either case (RFC 9562) and always written in lowercase. An id given in another form (empty, without hyphens, with braces or spaces)
    is a 400 (`http.bad_request`). A top-level id property that a body leaves out gets `validation.required` (see Request validation).
    A nested one, or one with a default, keeps the empty id: the validator checks it with `errors.Required(nameof(request.OwnerId), request.OwnerId)`.
    A new id type implements `IParsable<TSelf>` through `StronglyTypedId.Parse`/`TryParse`, like `TenantId`.
  - A `TenantId` is never bound from a request (ADR-0005): not from a route, a query string, a header or a body. Read it from `ITenantContext`.
  - In JSON, enums are written and read as their camelCase names (`OrgUnitStatus.Active` is `"active"`), and the document lists the names,
    never `null`: a nullable use is a `oneOf` of `null` and the enum's component, whichever use came first (C8).
    A number or an unknown name in a body is a 400 (`http.bad_request`). An enum bound from a route or a query string goes through `Enum.TryParse`,
    which takes numbers and any case: bind it as a string and check it in the validator.
  - In JSON, an instant (`DateTimeOffset`) is ISO 8601 with its offset (`InstantJsonConverter`): a date alone or a time without an offset is a 400
    (`http.bad_request`), since System.Text.Json would read it in the server's time zone. The server has none of its own: the browser turns a day into an instant.
    A request that sends days rather than instants, such as the import's people file (B8), names the browser's zone by its IANA name
    (`Intl.DateTimeFormat().resolvedOptions().timeZone`), checked with `TimeZones.TryFind` (Shared.Infrastructure, `Time`), and the server turns each day
    into its first instant there with `TimeZones.StartOfDay`, at that day's own offset, as the browser does for a day picked on screen (owner's decision, 2026-12-15).
    The document types instants as `date-time` strings.
  - JSON reads numbers only as JSON numbers, not as strings, so the document types integers as `integer`. It nests up to 72 levels:
    an audit entry's details may be 64 deep, and a list wraps them in three more (F4).
  - The OpenAPI document is served at `/openapi/v1.json` in every environment except Production, where it would lay out the whole API; integrations use a sandbox.
    The Scalar API reference is at `/scalar/v1` in Development, with its telemetry, AI chat and MCP integration off. Each build of the Host writes the document to
    `backend/artifacts/openapi/v1.json`, which the web client is generated from: commit it with the regenerated client.
    The Host writes it with `--write-openapi-document <path>` and exits without starting, so it maps every endpoint before `TryWriteApiDocumentAsync`.
    That build also fails when an endpoint breaks one of five rules: an `/api` endpoint outside `MapApiGroup`, request validators that never run,
    a validation problem it doesn't declare, a `TenantId` bound from the request, or a permission outside the catalog (D5).
- Every endpoint: `.RequirePermission(<Module>Permissions.X)`, `.WithName(...)`, `.Produces<T>()`, `.ProducesProblem(...)`,
  and `.ProducesValidationProblem()` when its request has a validator or a JSON body with a required member (see Request validation):
  the Host's build refuses one that can answer `validation.failed` without declaring it.
  Resource-level checks go in the handler through `IAuthorizationService` with the resource (see the resource check below).
  - `RequirePermission` (Shared.Infrastructure, `Security`; D4) is authorization metadata, checked before the endpoint's filters: no session gives 401,
    and a missing permission 403 `authorization.permission_missing`, before the CSRF and validation filters. Put it on a group to cover its endpoints.
    No exception for a module's endpoint: one on the caller's own record has a permission every signed-in user holds (`identity.me.manage`).
    The only endpoints without a permission: `GET /bff/login` and `POST /bff/logout` (`AllowAnonymous()`), the health endpoints, the OpenAPI document
    outside Production, Scalar in Development, and the SPA's built files (I6).
    `EndpointAuthorizationTests` (Sgc.IntegrationTests) reads the real Host's endpoints and fails on any other,
    `AllowAnonymous()` included: a new one needs an entry in its list, with the reason.
    ADR-0024 sets when an endpoint may have one: it must answer without a session, read and change no tenant data but the caller's own session,
    require `X-CSRF: 1` if it changes state, and stay out of Production if it describes the API. Any other endpoint without a permission needs a new ADR.
  - A permission is a constant in the module's Contracts: lowercase segments separated by dots, two or more, usually `<module>.<resource>.<action>`
    (`audit.read` has two). The first segment is the module that owns it. Name read permissions `….read`.
  - The module's `Add<Name>Module` registers each of its permissions in the catalog (D5) with its reach (ADR-0028), in one call per reach:
    `services.AddPermissions(PermissionReach.Tenant, TenancyPermissions.BrandingManage)`. The reach has no default, so a registration without one doesn't compile:
    - `OrgUnit`: its resources carry an org-unit path. A role assignment in any scope gives it, and the handler checks the resource;
    - `Tenant`: its resources belong to no org unit. Only a role assignment at Tenant scope gives it;
    - `EveryUser`: the caller's own, or what every user of the tenant sees. Every signed-in, active user holds it, and no role does.

    The catalog serves each permission's name, module and reach (`PermissionCatalog.Permissions`, `Find`).
    A name registered twice throws, whatever its reach. The Host's build refuses an endpoint whose permission isn't in the catalog (`TryWriteApiDocumentAsync`).
    `GET /bff/user` lists the catalog's permissions that the user holds, so the SPA can hide what they can't do.
  - A permission that a role can give (any reach but `EveryUser`) needs its texts in the web app (E9): `permission_<name, dots as underscores>` and the same
    with `_desc` in the three message files, `permissionModule_<module>` for a module's first one, and its lines in `web/src/features/roles/permission-labels.ts`.
    `PermissionMessagesTests` fails without them. The description says what the permission allows, for an administrator who composes a role.
  - `IPermissionResolver` decides, in the request's scope. `AddPermissionAuthorization<TResolver>()` registers the only one, which the Access module
    registers (Phase 1, C7): `TResolver` once per request, with `IPermissionResolver` forwarded to it, so the endpoint's check and a handler's resource check
    share one read. A second registration throws. Nothing reads an identity provider's roles: what a user holds comes from their role assignments in SGC.
    A resolver answers for one permission (`HasPermissionAsync`), says where a user holds one (`FindScopeAsync`, C6), and lists the catalog's permissions a user holds in one pass (`ListPermissionsAsync`),
    which `GET /bff/user` calls once, so it costs the same whatever the catalog's size.
  - Access's `AccessPermissionResolver` (C5, C7) is scoped: once per request, it reads the user's status by primary key (a deactivated user holds nothing,
    and so does a user the tenant doesn't have, not even the EveryUser permissions),
    Access's and Organization's authz versions, then the user's effective assignments from HybridCache under `t:{tenant}:authz:{user}:{access}.{organization}`,
    or from the database on a miss. They keep their dates and each check compares them with the clock, and Tenant Admin's permissions are the catalog's, read at each check.
    A scope (`FindScopeAsync`) comes from the same read (`EffectiveAssignments.ScopeOf`). The explainer, `GET /api/v1/access/explain` (C8),
    decides from the same read too, with `EffectiveAssignments.Explain`, which must agree with `Holds` and `ScopeOf` (`EffectiveAssignmentsTests`):
    change the three together.
    A miss is read with the request's own DbContext and stored (`HybridCacheEntryFlags.DisableUnderlyingData`, then `SetAsync`): HybridCache's factory
    is shared by the requests waiting on a key, so it must never capture a scoped service.
  - A resource check on an org unit (C6) goes through `IAuthorizationService`: `authorization.AuthorizeOnUnitAsync(user, permission, OrgUnitResource.At(path))`
    (Shared.Infrastructure, `Security`), or `OrgUnitResource.TopLevel` for the tenant's top level, which only Tenant scope covers. It returns a `Result`:
    a refusal is the endpoint check's own 403, `authorization.permission_missing`. The shared handler asks the resolver's `PermissionScope` (`FindScopeAsync`),
    which covers the tenant, a unit, or a unit and its sub-units (`Covers`, ltree's `<@`), and logs a refusal with its reason, ids only, without auditing it (ADR-0007).
    - Check after the 404s and before the domain's rules and the first write, on each unit the write touches: Organization's writes call
      `authorization.RefusalAsync(user, permission, units…)` (`Features/UnitAuthorization`), where a `null` unit is the top level.
    - `IAuthorizationService.AuthorizeAsync(user, resource, string)` takes a policy's name, not a permission: never call it with a permission.
    - A resource that isn't an org unit (a document, Phase 2) needs its own requirement and handler: the permission handler grants nothing on any other resource.
    - What a list tells about each row, such as `GET /units`' `canManageStructure`, comes from the same scope, in SQL: Organization's `UnitsWithin`
      (`path <@ ANY(@subtrees) OR path = ANY(@units)`) nested as an `EXISTS`, so the flags and the writes agree.
- Errors are RFC 9457 ProblemDetails with a stable `code`. A handler gets an expected failure as a `Result`/`Result<T>` holding an `Error`
  (`Error.NotFound("documents.document.not_found", "…")`) and returns `error.ToProblem()`: `Invalid` → 400, `NotFound` → 404, `Conflict` → 409, `Forbidden` → 403,
  `Unavailable` → 503 (a service SGC depends on failed or couldn't be reached, such as the identity provider: Phase 1, D2). An endpoint that can answer 503
  declares it (`.ProducesProblem(StatusCodes.Status503ServiceUnavailable)`). The SPA retries a query that gets a 5xx, never a change.
  Error responses come only from `error.ToProblem()`: never `Results.Problem`, `BadRequest(obj)` or `StatusCode(4xx)` with a body.
  - Codes are `<module>.<resource>.<reason>` and keep their meaning once shipped: the web app shows its own FR/HT/EN message for each code.
  - The description is English, for developers, and reaches the client as `detail`. Never put an exception message, SQL, or data the caller may not see in it.
- The Host calls `AddErrorHandling()` and, first in the pipeline, `UseErrorHandling()`. A status the framework sets gets the code `http.<reason>` (`http.not_found`).
  The SPA has messages for those of 400, 404, 413 (`http.payload_too_large`, the import's files) and 500. When a feature lets users meet another
  (429 with rate limiting), add the status to `ErrorMessagesTests`' `_frameworkStatuses` and the code's messages.
  Outside Development, an unhandled exception is a 500 without its message or stack trace.
- Next in the pipeline, `UseTenantResolution()` gives each request its tenant (ADR-0005). A request without an active tenant gets a 404 with the code `tenancy.tenant.not_found`.
  - The health endpoints short-circuit where routing runs (`MapDefaultEndpoints`), so liveness never needs the database. Routing runs first as long as the Host
    doesn't call `UseRouting()`; if it ever does, the call goes before `UseTenantResolution()`.
  - Authentication and authorization come after it, so sign-in already knows the tenant. Call `UseAuthentication()` and `UseAuthorization()` explicitly:
    without the calls, `WebApplication` adds both middlewares first in the pipeline. `HostTests` checks all three rules.
- Last in the pipeline, `UseWebApp()` (Shared.Infrastructure, `Http`; ADR-0012, ADR-0025, I6) serves the SPA when the web root holds `index.html`,
  which only the image's does: in development Vite serves it.
  - The built files go through `MapStaticAssets`: Vite's `assets/`, named after their content, are cached for a year (`immutable`);
    `index.html` and `theme-init.js` are revalidated (`no-cache` with an ETag). It forces `ReloadStaticAssetsAtRuntime` off, so a build serves like a publish.
  - A GET or HEAD that no endpoint matched, outside `/api`, `/bff` and `/health`, for a path without a file extension, gets `index.html` for the SPA's router.
    An unknown `/api` route stays a 404 problem, and so does a health check at a wrong path.
  - It's a middleware, not a fallback endpoint (`MapFallbackToFile`): routing checks methods before route constraints, so a catch-all endpoint
    turns the 404 of an unknown path into a 405, or the 405 of a known route into a 404. Don't add one.
  - `EndpointAuthorizationTests` allows the built files' endpoints by a predicate (ADR-0024): public files, the same for everyone,
    never under `/api`, `/bff` or `/_content` (a package's files, which need an entry of their own).
- Request validation: one `internal sealed` `IRequestValidator<TRequest>` per request type, next to its endpoint, registered with
  `services.AddRequestValidators(typeof(<Name>Module).Assembly)` and run by `.WithRequestValidation()` on the module's route group.
  - It's stateless and never queries the database. Rules computed from the request alone go there: `errors.Required(…)`, `Length`, `Range`, `Matches`,
    and custom checks such as a color's contrast through `Add(field, code)`. Rules that need stored state (uniqueness, lifecycle) live in the domain and return a `Result`.
  - A failure is a 400 problem with the code `validation.failed`, whose `errors` map each camelCase field to one code.
    Codes carry no arguments: the web form's zod schema already knows the limits.
  - Before the validators, `.WithRequestValidation()` refuses a JSON body that leaves out a required member, with `validation.required` on each one,
    in the same problem as the validators' errors (owner's decision, 2026-12-14). A member is required when its constructor parameter has no default value,
    which is what the OpenAPI document lists as `required` (`HostServicesTests` checks that they agree). A member sent as `null` is present:
    so `{}` never stands for `null` where `null` means something (`POST /units/{id}/move` to the top, `PUT /units/{id}/head` to clear).
    - Give an optional member a default, last in the record: `CreateUnitRequest(string Code, …, OrgUnitId? ParentId = null)`.
    - A member that may be empty but not `null`, such as a role's description or permissions (C2), gets `validation.required` for `null`
      in its validator: `Length` lets `null` through, and `Required` refuses the empty value too.
    - Only the body's top-level members are checked. In a nested object, check what's needed in the validator, and don't give a nested
      nullable member a meaning for `null` (Phase 1 spec, Follow-ups).
    - Take the body as a parameter of its own: the build fails on a JSON body it can't find among the handler's parameters (inside `[AsParameters]`).
    - Such an endpoint reads its body twice, so it keeps it in memory, never on disk, up to `RequestValidationExtensions.MaxBodyLength` (1 MiB):
      a longer body gets 413. A feature that needs longer bodies raises it, and adds the 413's messages if users can meet it.
  - Put `Length` before `Matches`, so that oversized text never reaches the pattern. A null argument, such as an optional body that wasn't sent, isn't validated.
  - An email address's shape is `EmailAddress.IsValid` (Kernel), with `EmailAddress.MaxLength`, wherever one is taken: the import's people file (B8)
    and the invitations (D3, D7) accept the same addresses, with no character or form that Keycloak refuses (`IdentityProviderAdminTests` checks it:
    run it when Keycloak's version changes). Two addresses are the same whatever the case of their ASCII letters:
    compare them with `EmailAddress.Comparer` or `Fold` in .NET, and with `lower(email COLLATE "C")` in a query (`EF.Functions.Collate(…, "C").ToLower()`),
    which lowers ASCII letters only: the database's own collation follows the locale an installation chose.
    A role's name (C2) is unique the same way, with `Role.NameKey` in .NET (owner's decision, 2026-12-15).
- File uploads: a multipart form in the API group, as the org chart's import (B7, `ImportOrgChart`) and the invitations' (D7, `ImportInvitations`).
  `CsvUpload` (Shared.Infrastructure, `Csv`) has what they share: `.TakesFiles(maxRequestLength)`, which sets the antiforgery, request and form limits below
  on the endpoint, a CSV file's own limits, which the request's validator must check, and `ReadAsync`. `CsvReader` reads the rows.
  - The endpoint calls `.DisableAntiforgery()`: ASP.NET Core adds antiforgery metadata to form endpoints, the Host has no antiforgery middleware,
    and the group's `X-CSRF: 1` is the CSRF defence (ADR-0006). The CSRF filter runs after binding, so the form is read before a request without the header is refused.
  - Bind the files and fields with an `[AsParameters]` record whose parameters carry `[FromForm(Name = "camelCase")]` (`IFormFile?` for an optional file).
    Its validator checks that the files it needs are there, and each file's size, with a code on the file's field.
  - Limit the whole request with `.WithMetadata(new RequestSizeLimitAttribute(…))`, and declare `.ProducesProblem(StatusCodes.Status413PayloadTooLarge)`.
    The server refuses a longer request from its `Content-Length` (413), before reading the body, then closes the connection: a browser still sending
    may see a network error instead, so the SPA checks the sizes before sending.
  - Give the form that limit as its section limit and memory threshold, `.WithFormOptions(multipartBodyLengthLimit: …, memoryBufferThreshold: …)`, so
    every section stays in memory: nothing is buffered to disk, and the image's is read-only. A section over the form's limit gets a bare 400
    (`http.bad_request`), which is why a file's own limit is the validator's.
  - Read a file once into memory, and never save it to disk.
- Lists: the contract F4 set (`GET /api/v1/audit/entries`, `ListAuditEntries`), for every list endpoint.
  The exceptions answer `{ items }` without paging: a set read whole to be drawn whole, the org chart's units (`GET /units`, B5),
  a set fixed in code, the permission catalog (`GET /access/permissions`, C1), and a picker's lookup, which gives at most 20 rows, the best first:
  whoever doesn't find theirs types more (`GET /users/lookup`, D6).
  - Keyset paging, never `OFFSET`. The request takes `pageSize` (1–100, with a default per list: 50 for the audit log) and an opaque `cursor`.
    The answer is `{ items, nextCursor }`, with `nextCursor` null on the last page. No total count: counting a large set costs as much as reading it,
    so the SPA keeps the cursors it visited to go back.
  - The query reads one row more than the page to know whether another follows. The cursor is the last item's sort key as text (the audit log's `seq`),
    but clients treat it as opaque, so its form may change. One that doesn't parse is a 400 (`validation.format` on `cursor`).
    A key of several columns, such as a name and an id, goes through `PageCursor` (Shared.Infrastructure, `Http`), base64url text,
    and the query compares the row with `EF.Functions.GreaterThan(ValueTuple.Create(…), ValueTuple.Create(…))` (`ListPositions`, `ListRoles`).
  - Sort by an allow-listed column, with a unique key last (the id, or `seq`), so that no two rows tie across pages.
  - Search text with `ILike(Unaccent(column), Unaccent(pattern), LikePattern.Escape)`, the pattern from `LikePattern` (Shared.Infrastructure, `Persistence`),
    which escapes what the user typed: never build one by hand. On people, each word typed must match the name or the address, in any order (`UserSearch`, D6).
    Cap the length, and the words when each adds a condition, and refuse control characters: Postgres can't take a NUL.
  - Filters are query parameters, checked by the request's validator: "any of" as a repeated parameter (`action=a&action=b`) with a cap;
    instants as ISO 8601 with an offset (a date alone or a time without an offset is a 400), a range as `from` included and `to` excluded.
    Postgres keeps microseconds and Npgsql cuts finer ticks, so round a bound up to the microsecond, as `ListAuditEntries` does.
  - Bind the query parameters with an `[AsParameters]` record whose parameters carry `[FromQuery(Name = "camelCase")]`, so the OpenAPI document
    names them as clients send them. Bind instants as strings and parse them in the validator, so that a bad one is a field's code rather than `http.bad_request`.
  - The permission predicate and every filter go in SQL, before `Take`. Never filter or check permissions on a page in memory.
    An OrgUnit permission's predicate is the user's scope (`IPermissionResolver.FindScopeAsync`) on the rows' unit paths, as Organization's `UnitsWithin`.

## Authentication

The backend-for-frontend (ADR-0006, task D2): an encrypted session cookie, and OpenID Connect with Keycloak to sign in. The browser never holds a token.

- The Identity module configures it, in `AddIdentityModule`: the cookie `__Host-sgc` and the OpenID Connect scheme, with `IdentityProvider:*` and `Bff:*` checked at startup.
  Don't add another scheme or configure these elsewhere.
- The cookie is the default challenge and forbid scheme: a request without a session gets 401, a forbidden one 403, never a redirect. Only `GET /bff/login` challenges OpenID Connect.
- Claims keep their JWT names (`sub`, `name`, `email`). Application code reads the user from `SgcClaimTypes`, never from `sub`.
  The session drops an identity provider's `roles`: SGC assigns its own (ADR-0007, C7).
- Signing in (D3, `SignInEvents` then `Features/SignIn`) finds the `User` by (issuer, subject) in the request's tenant and never creates one
  (Phase 1 task D4, ADR-0027), and adds `sgc:user_id` and `sgc:tenant_id` to the session. It first removes every `sgc:*` claim that came from the identity provider.
  - An `Invited` user becomes `Active` at their first sign-in, which the audit log records as `identity.user.signed_in` with `firstSignIn`, and no other fact.
    It's decided under the users lock (`LockUsersAsync`) on the row read again once the lock is held, so a deactivation (D5), which takes the lock too,
    is never undone. An active user's sign-in doesn't write the status, and takes no lock.
  - An account the tenant doesn't have is refused with `identity.user.not_invited`, a deactivated user with `identity.user.deactivated`: no session,
    nothing saved or published. The log names the account by its subject, never its address, and logs an error naming both issuers when the token's
    isn't the configured one (`IdentityProviderOptions.Issuer`), under which users are invited and seeded: then nobody can sign in.
  - A refusal ends the account's sessions at the provider through the admin port (`EndSessionsAsync`), outside any transaction: otherwise the provider
    would sign the same account in again at the next attempt, and nobody could sign in with another account from that browser (owner's decision, 2026-12-21).
    The browser then goes straight to `/?error=<code>`, where the landing page shows its message. It never goes through the end-session endpoint:
    the ID token would reach the browser, which ADR-0021 allows at sign-out only. If the port fails, the refusal stands and a warning says
    the provider's sessions remain. The call ends every session of the account at the provider, not only this browser's.
  The cookie ends a session without both claims, and, at each request, the session of a user who isn't `Active` or whom the request's tenant
  doesn't have (Phase 1 task D5): `SessionCookieEvents` reads the status by primary key, without a cache, so a deactivation reaches every instance
  of the Host at the user's next request, which gets 401. The user comes from the session, never from a request.
  Identity reads it with `ClaimsPrincipal.FindUserId()` (`SessionClaims`, internal). Other modules ask `IIdentityQueries.FindUserId(principal)`
  (`Identity.Contracts/Queries`, E3), such as for an event's actor; they never parse `sgc:user_id` themselves.
- The session keeps the ID token, for sign-out, and no other token (ADR-0021). Never turn `SaveTokens` on.
  The cookie stays in one chunk, under 4 KB (`BffAuthenticationTests`): put a claim in the session only when the Host reads it.
- An endpoint outside `/api` that changes state requires `X-CSRF: 1` with `.RequireCsrfHeader()`, as `POST /bff/logout` does.
- **The identity provider's admin port** (Phase 1, D2; ADR-0027, ADR-0013): `IIdentityProviderAdmin` (Identity, `Infrastructure/IdentityProvider`)
  creates a user or finds the one with that address, sends the account set-up email, enables and disables a user, and ends their sessions at the provider.
  Its only adapter, `KeycloakIdentityProviderAdmin`, calls Keycloak's Admin REST API with `HttpClient`, as the realm's client `sgc-admin-api`.
  - Its URLs come from `IdentityProvider:Authority` (`…/realms/{realm}` gives `…/admin/realms/{realm}/` and the token endpoint): the token and the calls
    must use one base URL, since Keycloak 26.8.2 checks that an Admin API token carries the Admin API's URL as its audience.
    Startup refuses a missing `IdentityProvider:Admin:ClientSecret` (`ClientId` is `sgc-admin-api` by default). An authority that isn't a realm's URL
    doesn't stop the Host, since signing in works with any OpenID Connect provider (ADR-0006): the port is then `UnsupportedIdentityProviderAdmin`,
    whose every call logs an error and is unavailable. Nothing calls Keycloak at startup, and no health check does: the Host serves without the admin API.
  - `KeycloakAdminToken` (a singleton) asks for the service account's token with the client credentials grant (`client_secret_basic`), keeps it until
    30 seconds before it expires, and is asked again once when the Admin API answers 401. One request asks at a time, and the calls that wait share
    its token or its failure: it belongs to no call, so a call stops waiting at its own cancellation or deadline, and the request goes on for the others.
  - Each call is one attempt, with one deadline of 10 seconds for all its requests (the token, the second attempt after a 401, the search after a 409).
    A failure is an `Error` from `IdentityErrors`: `identity.provider.unavailable` (503: a network failure,
    a timeout, a 5xx or a 429, or a refused client, which the log names as a configuration error), `identity.provider.user_not_found` (409)
    and `identity.provider.refused` (409, a 400 from Keycloak). Retrying is the caller's: Wolverine's for a handler, the user for an endpoint.
    A canceled call throws.
  - Keycloak's answer never reaches a client or a log: the log keeps the operation, the status, the user's subject, and a refusal's field and key
    when they're plain words (never Keycloak's `params`, which quote the value). The HTTP client's own logs, their scopes and its spans' `url.full`
    leave out query strings, and its logs leave out header values (.NET 9 and later), so the search by address and the token stay out of them:
    `IdentityProviderAdminTests` checks it.
  - Contract tests against the pinned Keycloak (`IdentityProviderAdminTests`, with `KeycloakFixture`, whose Mailpit receives the realm's emails) check each
    method, what the service account may not do, and that a token without `kc-admin-api` gets 401. Run them when Keycloak's version changes.
- **Invitations** (Phase 1, D3; ADR-0027): `POST /api/v1/users/invitations` and `POST /api/v1/users/{id}/invitation/resend`, with `identity.users.manage`
  (Tenant reach), in `Features/Invitations`. `UserInvitations` takes ADR-0027's steps, which the import of a people file (D7) reuses:
  - `POST /api/v1/users/invitations/import` (D7, `ImportInvitations`, `PeopleFile`) takes the org chart import's people file. A dry run, the default,
    or a file with an error invites nobody. A commit invites at most 100 people, one transaction each, for 30 seconds at most, and answers how many are left:
    the client sends the file again (owner's decision, 2026-12-26). It stops when the provider is unavailable, and skips a line whose address a user has already.
    A line is checked with `InviteUserRequestValidator`, so a rule for an invitation by hand holds for the file too.
  - The language is the request's, else the tenant's default (`ITenancyQueries.GetLocalesAsync`), and one the tenant enables (`identity.invitation.language_not_enabled`).
    A language the administrator picked becomes the user's own `Locale`; the default leaves it `null`, so the user follows the tenant's (owner's decision, 2026-12-19).
  - It checks the address (folded, see Endpoints), calls `CreateOrFindUserAsync` outside any transaction, then, in a transaction under `LockUsersAsync`
    (`identity.users:` and the tenant), reads the address and the (issuer, subject) again, and `User.Invite` refuses a taken one (`emailTaken`,
    as `Role.Create`'s `nameTaken`) or makes the user `Invited`, which raises `UserInvited`, saved in that transaction.
    No unique index on the address: the lock decides, and the unique (tenant, issuer, subject) index backs it (owner's decision, 2026-12-19).
    An account the provider has already, from an invitation that failed halfway or another tenant of the realm, is taken unchanged.
  - The provider's failure saves nothing. A save that fails after the provider created the account leaves it there, and the next attempt finds it.
  - `InvitationEmailHandler` (`UserInvited`, `UserInvitationResent`) asks the provider for the set-up email, for a user who is still `Invited`, valid for
    `Identity:InvitationLifetime` (7 days by default, checked at startup). Unavailable throws, for Wolverine's retries, and so does a refusal: the provider
    refuses a disabled account, which a reactivated user has until D5's handler enables it. A missing account, or a user the tenant
    doesn't have, is unprocessable.
  - The user keeps when the invitation was last asked for and when its email left (D9, `InvitationRequestedAt`, `InvitationEmailSentAt`): the handler
    records the second once the provider has taken the email (`RecordInvitationEmailAsync`), and sending the invitation again clears it. The handler skips a user who has it,
    so a message handled twice sends one email (owner's decision, 2026-12-26). `GET /users` and `GET /users/{id}` give both as `invitation`, for an `Invited` user only
    (`PendingInvitation.Of`), with a `state` by the server's clock (`sent`, `sending` for 10 minutes, `notSent`, or `unknown` without the first date; E8):
    the web app shows that one and never compares the dates itself. `GET /users?invitationSent=false` finds the ones whose email hasn't left. "Left" isn't "arrived": never say so on screen.
    The date is recorded only for the invitation the handler read, so one sent again during the provider's call still sends its own email.
  - The email's text (D8) is the realm's, in `fr`, `ht` and `en`: `localizationTexts` in `deploy/keycloak/sgc-dev-realm.json`, neither `web/messages` nor
    a resource of the backend. `deploy/keycloak/README.md` says how it's written. `DevRealmTests` checks the texts, and `IdentityProviderAdminTests`
    the emails Keycloak makes of them: run both when a text or Keycloak's version changes.
  - `UserInvited`'s data is the language and whether the account existed, never the address (owner's decision, 2026-12-19).
  - Invited users' issuer is `IdentityProvider:Authority` without a final slash (`IdentityProviderOptions.Issuer`), as their sign-in's.
  - `UserStatus` (Identity.Contracts, stored by name) is `Invited`, `Active` or `Deactivated`, and `UserSummary` carries it: only an `Active` user's
    assignment counts for last-admin protection (`RoleWrites`).
  - `identity.user.unknown` (404) is a user id the tenant doesn't have. `identity.user.not_found` means the session's own user, which the SPA treats as signed out.
  - A name refuses the characters Keycloak's `person-name-prohibited-characters` refuses (`InviteUser.PersonName`), so that it gets a field's code rather than
    `identity.provider.refused`. `IdentityProviderAdminTests` checks that both refuse the same: run it when Keycloak's version changes.
  - The email names `sgc-web` without a redirect URI, so Keycloak's last page links to that client's home URL, which must be SGC's public origin
    (`deploy/keycloak/README.md`). `InvitationFlowTests` follows the link through Keycloak's pages.
- **Deactivation** (Phase 1, D5; ADR-0027, ADR-0028): `POST /api/v1/users/{id}/deactivate` and `/reactivate`, with `identity.users.manage`,
  in `Features/Deactivation`. A user's assignments and role assignments stay.
  - `User.Deactivate` refuses oneself, a deactivated user, and the holder of the last Tenant Admin assignment that counts, which the handler asks
    `IAccessQueries` under the users lock then Access's roles lock (see Persistence). `User.Reactivate` gives back `Active`, or `Invited` to a user
    who never signed in, under the users lock alone. Both read the administrator's own status again once the lock is held
    (`identity.user.deactivated`, 403): one deactivated while their request waited must not undo it, or deactivate someone else.
  - `ProviderAccountHandler` (`UserDeactivated`, `UserReactivated`) makes the provider's account follow: disabled with its sessions ended, or enabled.
    It reads the status rather than trusting the event, since the two events' messages may be handled in either order, and reads it again after its calls.
    A new handler that copies SGC's state to an outside system does the same.
  - Tests share one Keycloak: a test that deactivates a user there invites one of its own, never a development account (`DeactivationFlowTests`).
- Sign-in is tested against a real Keycloak with the development realm (`KeycloakFixture`). Other integration tests replace it with a test authentication handler (ADR-0006):
  `ApiHost` (Sgc.IntegrationTests) copies the Host's middleware order with the Tenancy, Organization, Access and Audit modules, Access's resolver,
  and Identity's users (`AddIdentityUsers`: the invitations, deactivation, the list and the lookup, and `IIdentityQueries`). It doesn't add `AddIdentityModule`, which would add its own authentication.
  Its identity provider's admin port is in memory (`host.IdentityProvider`, a `FakeIdentityProvider` that records its calls and fails the ones a test asks it to),
  with `ApiHost.Issuer` as the issuer.
  - It signs requests in as `TestUser.Admin()`, who holds Tenant Admin at Tenant scope through a role assignment, so every permission,
    as `TestUser.Reader()`, a user with no role, who holds the EveryUser ones, or as a user a test added (`new TestUser(id)`), who holds what their assignments give.
  - A user belongs to one tenant, so the admin and the reader are each tenant's own: `TestUser.AddToTenantAsync` adds them to each tenant
    a Host serves, with the Tenant Admin role if the tenant has none, as the database's superuser: no event and no audit entry.
    Their ids are `host.AdminId` and `host.ReaderId` (`TestUser.AdminIn(tenant)`), such as an audit entry's actor; `TestUser.Admin().Id` throws.
    `TestUser.GiveTenantAdminAsync` gives another user Tenant Admin the same way.
  - A user the tenant doesn't have holds nothing, not even the EveryUser permissions: a test's user is one of the tenant's.
  - It runs no seeder of the development tenant, such as Access's default roles (C3), so an endpoint's tests start from a tenant with its admin,
    its reader and its Tenant Admin role only. A test that counts roles or assignments counts those too.
  `BffHost` runs the Audit module too, so both append real audit entries (`AuditEntriesAsync`). With `RecordEvents`, recording handlers run beside the audit module's
  and fill `RecordedEvents`.
  `BffHost` and `HostFactory` start in Development, so Identity's `DevelopmentUsersSeeder` adds the realm's `admin`, `author` and `reader@demo.test`
  to the tenant before anyone signs in (Phase 1 task D1), keyed by the configured issuer and the realm file's fixed ids, with no audit fact.
  Their first sign-in finds them. `outsider@demo.test` is the realm's account that SGC doesn't know, whose sign-in is refused (D4).
  A test that counts users counts the seeded ones too. A sign-in never creates a user: a test that needs one who signed in saves them with
  `SignedInUsers.Create` (an active user and their first sign-in, whose `UserSignedIn` the audit log records). A test that calls `SignInUser` itself,
  as the OpenID Connect callback does, resolves it from `BffHost.CreateScope()`, a scope in the Host's tenant.
  Access's seeder then gives the tenant its default roles and `admin@demo.test` Tenant Admin (C3, C7), with their audit facts: `BffHost` runs the
  Organization and Access modules for that, and for Access's resolver. `HostFactory` adds the demo tenant's test admin and reader once the Host has started.
  A Development host without the development tenant, built without a database (`BffSettingsTests`) or for a missing tenant (`HostPipelineTests`),
  removes `DevelopmentTenantSeeding` from its services: otherwise it refuses to start (A2).
  `HostFactory` (`RealHost/`) starts the real Host instead (`Program.cs`, through `WebApplicationFactory`) and keeps its cookie and OpenID Connect:
  a request with the test headers is signed in, any other one meets the real cookie scheme.

## Persistence

- One `internal sealed class <Name>DbContext : ModuleDbContext` per module (architecture test), registered with `AddModuleDbContext<T>(configuration, schema)`.
  Its constructor takes `(DbContextOptions<T> options, ITenantContext tenantContext)` and passes both to the base.
  That gives the module schema, snake_case names, `uuid` ids, `timestamptz` instants, application-generated keys (plain `Guid` keys too)
  and `<schema>.__ef_migrations_history`. Instants are `DateTimeOffset`. Npgsql writes one only with a zero offset, and Postgres keeps microseconds:
  an aggregate that keeps an instant from a request turns it to UTC and cuts it to the microsecond (`Assignment.Instant`), so it returns what is stored.
- Entity configuration goes in `IEntityTypeConfiguration<T>` classes, or in the `ConfigureModel` override. `OnModelCreating` is sealed.
- Tenancy (ADR-0005) is automatic. Every `ITenantOwned` entity gets the named `"tenant"` query filter, and its `TenantId` becomes a concurrency token
  (UPDATE and DELETE also match the original tenant). Every connection EF Core opens gets `app.tenant_id` for row-level security.
  Read the tenant from `ITenantContext`. `TenantContext.Set` is internal to Shared.Infrastructure (its HTTP and message middleware, the development tenant's seeding, later its jobs code).
  A singleton never takes `ITenantContext`, or anything scoped. `AddServiceDefaults` validates scopes in every environment: the Host fails at startup,
  or, for a singleton built by a factory delegate, when it's first resolved.
  Without a tenant, EF Core queries and saves of tenant-owned entities throw, and raw SQL sees no rows.
- Every entity declares its tenancy, or building the model fails: it implements `ITenantOwned`, or it's a global table configured with `.IsGlobal()` (`tenancy.tenants`).
  `PersistenceTests` lists the global tables that ADR-0005 allows: a new one is the owner's decision.
  - Children of a tenant-owned aggregate are `ITenantOwned` too.
  - No implicit many-to-many: map the join table as an explicit `ITenantOwned` entity.
  - `OwnsOne` stays in the owner's row. `OwnsMany` is stored with `.ToJson()`, or becomes an `ITenantOwned` entity.
  - A type derived from a global type can't be tenant-owned.
- Reads: `AsNoTracking()` and project to DTOs in the query. No lazy loading. No `Include` chains for list endpoints.
- Concurrency: `builder.HasXminConcurrencyToken()` on aggregates that have concurrent writers (a shadow property, no column).
  The handler catches `DbUpdateConcurrencyException` and returns a Conflict from `<Name>Errors`, `<module>.<resource>.concurrent_change`
  (409, as `tenancy.branding.concurrent_change`), and nothing is saved.
  - That covers two requests at once, not a form that stayed open while someone else saved. When losing that change matters, as for a role (E9),
    each answer has a `version` (the `xmin`, as text that clients treat as opaque), and the change's request requires the one the user started from.
    The aggregate takes `stale`, decided under the module's lock, and refuses with the same code, after "nothing changes": the same request sent again
    after a lost answer still succeeds. `RoleVersions` and `Role.Change` are the example.
- An authz version (ADR-0007) is a value per tenant in the schema of a module whose data access decisions read (Organization, B6; Access, C4),
  under which Access caches a user's effective assignments. Each bump takes a new value from a sequence, never `+ 1`: a value rolled back
  is never used again, so a cache filled inside an uncommitted change is never read after its rollback.
  A save that can alter an access decision bumps it in its transaction: `OrganizationDbContext.SaveChangesAsync` does that from its tracked changes
  (`AuthzVersioning`), and so does `AccessDbContext.SaveChangesAsync` for a role assignment or a role's permissions (`AccessAuthzVersioning`).
  Each refuses such a save outside a transaction, so a new write path can't forget it. A statement that changes such data
  outside the change tracker, such as a subtree's paths, runs in the transaction of a save that bumps it, or calls `BumpAuthzVersionAsync` itself.
- A tree is an `ltree` path (ADR-0004), as Organization's org units (B2):
  - the path is a domain value object (`OrgUnitPath`) whose labels are the ids from the top, so a rename never rewrites it;
  - Infrastructure stores it with a converter to Npgsql's `LTree`, with a GiST index. EF Core first discovers the value object's type as an entity,
    and drops it only when it finalizes the model, after the tenancy rules: call `modelBuilder.Ignore<TPath>()` in `ConfigureModel`;
  - a subtree's paths change in one raw `UPDATE` through the DbContext, which matches `tenant_id` itself (`OrgStructure.MoveSubtreeAsync`).
    The one exception is a write that holds the tenant's whole tree tracked, the import (B7): it creates units under units that move, in memory,
    so each descendant takes its path from its parent with `OrgUnit.FollowParent`, parents first, and the save writes them through the change tracker.
- A rule that reads other rows of the tenant (a unique code, the shape of a tree) is decided under a lock that serializes the writes it concerns:
  in a transaction, first take the tenant's lock with `db.LockTenantAsync("<module>.<what>", tenant, ct)` (Shared.Infrastructure, `Persistence`),
  a `pg_advisory_xact_lock`, then read, decide and save (Organization's `OrgStructure.LockAsync`, Identity's `UserWrites.LockUsersAsync`,
  Access's `RoleWrites.LockRolesAsync` for roles and role assignments, last-admin protection included).
  A unique index backs a uniqueness rule anyway, except the users' address, which the lock alone decides (Phase 1 task D3, see Invitations).
  Take "now" once the lock is held, so that a request that waited decides at the instant it decides.
  - A rule that another module's writes can break too takes that module's lock in its own transaction, by the name its Contracts publish
    (`AccessLocks.Roles`), then asks its queries (ADR-0030, which says when). The only one is Identity's deactivation (Phase 1 task D5),
    which takes `identity.users`, then `access.roles`: nothing takes them in the other order, or the two would deadlock.
- Raw SQL only through the DbContext's `Database.SqlQuery`, `ExecuteSql` or `FromSql`, always parameterized, so the RLS connection interceptor applies.
  Never open `Database.GetDbConnection()` yourself, and no Dapper: a connection EF Core doesn't open never gets `app.tenant_id`.
  No `NpgsqlConnection`, `NpgsqlDataSource`, `IDbConnection` or command of a module's own either (`PersistenceTests`).
- `ExecuteUpdate` and `ExecuteDelete` go through the query filter. Never `SetProperty` on `TenantId`: only row-level security would stop it.
- Connections use session pooling. `UseModulePostgres` refuses `Multiplexing` and `No Reset On Close`. Never put transaction-mode PgBouncer in front:
  `app.tenant_id` is a session setting, and another transaction could get it.
- `IgnoreQueryFilters()` is forbidden outside allow-listed system code. `PersistenceTests` keeps the list, empty so far, for it and `GetDbConnection()`.
- Data Protection (C8, ADR-0006, ADR-0020) is configured once, by `AddIdentityModule`: application name `sgc`, which never changes, and keys in
  `identity.data_protection_keys`. Never configure it anywhere else (application name, key store, key lifetime, `KeyManagementOptions`; `DataProtectionTests`).
  Framework calls such as `AddAuthentication` add it themselves, which is fine.
  Don't protect data stored for the long term (an SMTP or identity provider secret) with `IDataProtector`: revoking the keys after a leak would make it unreadable.

## Migrations

- `dotnet ef migrations add <Name> --project backend/src/Modules/<M>/Sgc.Modules.<M> --context <M>DbContext --output-dir Infrastructure/Migrations`
- The module needs `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets="all"`, with `<PrunePackageReference Remove="Microsoft.EntityFrameworkCore.Design" />`
  next to it, since `Directory.Build.props` prunes it everywhere else; see Image) and an `internal sealed` `IDesignTimeDbContextFactory<<M>DbContext>`
  that builds options with `UseModulePostgres("Host=design-time", <M>DbContext.Schema)` and passes `new TenantContext()` (no tenant).
  The tools create the context through it; no database is needed.
- EF generates migrations as `public` classes. Leave them so: the architecture test exempts `Migration` subclasses.
- `HasXminConcurrencyToken()` shows up in a migration as `AddColumn<uint>("xmin", type: "xid", rowVersion: true)`. The generated SQL has no statement for it. Leave it as it is.
- Every new table with `tenant_id` calls `migrationBuilder.EnableTenantRls("<schema>", "<table>")` in the same migration.
  Dropping the table drops its policy; a migration that enables it on an existing table calls `DisableTenantRls` in `Down`.
- The migration service applies them (`DatabaseMigration.RunAsync`, which nothing else calls: architecture test), and the Host waits for it to complete. It runs, in order:
  1. the default privileges for `sgc_app` (below);
  2. Wolverine's storage;
  3. each module's migrations, registered by `AddModuleDbContext`. Modules migrate in registration order, with no dependency between them:
     a migration never uses another module's tables (ADR-0002);
  4. it takes `sgc_app`'s rights away on every `__ef_migrations_history`, even when a module's migration failed;
  5. in Development only, the development seeders.
- The migration service calls each module's `Add<Name>Persistence` and nothing else of the module (architecture tests).
  `Add<Name>Persistence` registers the DbContext and the development seeders only, and `Add<Name>Module` calls it.
  Everything else (handlers, validators, hosted services, options) goes in `Add<Name>Module`: in the migration service, which runs as `sgc_migrator`,
  it would bypass row-level security or fail on services only the Host has. The migration service never registers messaging.
- Development data comes from two kinds of seeders. Each runs on every start, so it adds only what's missing. Each runs in its own scope,
  and saves entities through its module's context, never raw SQL.
  - Global rows, such as the demo tenant: an `internal sealed` `IDevelopmentSeeder`, registered in `Add<Name>Persistence` with `services.AddDevelopmentSeeder<T>()`.
    The migration service runs it after the migrations, as `sgc_migrator`, without a tenant, so EF Core's tenant checks keep it to global rows.
    It saves nothing that raises an integration event: that throws, since messaging isn't registered.
  - A tenant's rows, such as users, roles and assignments: an `internal sealed` `IDevelopmentTenantSeeder` (Phase 1, A2), registered in `Add<Name>Module`
    with `services.AddDevelopmentTenantSeeder<T>()`, never in `Add<Name>Persistence` (`MigrationServiceTests`).
    The Host runs it while it starts, in Development only, once Wolverine has started and before the web server listens.
    It runs as `sgc_app`, under row-level security, inside the development tenant (`Tenancy:DefaultTenantSlug`), which the migration service's seeders add.
    It may raise integration events, which the outbox publishes and the audit log records, and ask other modules' Contracts.
    Seeders run in the order of their registration, which is the order of the modules in the Host's `Program.cs`. One that fails stops the Host.
- Two database roles (`deploy/postgres/init/01-roles.sql`):
  - `sgc_migrator` runs the migrations and owns every schema and table. It has `BYPASSRLS`: row-level security is forced, so it applies to the owner too,
    and a data backfill in a migration is system work across every tenant. It never serves a request.
  - `sgc_app` is the Host's role: it owns nothing, and row-level security always applies to it. Never give it `BYPASSRLS`.
    The Host refuses to start otherwise (`AddAppRoleCheck`, before any hosted service starts): connected as another role,
    superuser or `BYPASSRLS`, owning anything, or a member of a role that is or does.
  - Before anything else, the migration service sets default privileges, so each object `sgc_migrator` creates
    gives `sgc_app` its rights at creation: `USAGE` on schemas, `SELECT, INSERT, UPDATE, DELETE` on tables and views, `USAGE` on sequences.
    Write no `GRANT` to `sgc_app` in a migration.
  - A migration may take rights back on a table it creates, and nothing gives them back: `REVOKE UPDATE, DELETE ON <schema>.<table> FROM sgc_app`
    (the Data Protection keys, C8; the audit log, F1). Use `DatabaseRoles.AppRole` for the name, which is the same in every environment, as the migrator's is.
  - Because `sgc_migrator` bypasses row-level security, anything that runs with its rights shows every tenant's rows to `sgc_app`:
    - a view over tenant data is created `WITH (security_invoker = true)`, so that it reads as the caller (`DatabaseRolesTests` shows the difference);
    - no materialized view over a tenant-owned table;
    - no `SECURITY DEFINER` function.

    `SchemaSecurityTests` (Sgc.IntegrationTests) migrates every module and fails on each of the three, and on a `tenant_id` table whose row-level security
    isn't forced, whose `tenant_isolation` isn't the policy `EnableTenantRls` writes, or that has another permissive policy:
    Postgres ORs permissive policies, so a second one would widen access. A restrictive policy only narrows it, and is allowed.
- Extensions are created by the database's superuser (`deploy/postgres/init/02-extensions.sql`): `ltree`, `pg_trgm`, `unaccent` and `vector` (ADR-0004).
  A migration never creates an extension; `sgc_migrator` can't create `vector`. The first column of an extension's type makes EF Core add
  `AlterDatabase().Annotation("Npgsql:PostgresExtension:…")` to the migration: remove it from `Up` and `Down`, and leave the snapshot as it is.
  Test databases get the same extensions: `RolesDatabase` runs `02-extensions.sql` on `template1`.
- Inspect the SQL (`dotnet ef migrations script`) before committing. Never edit an applied migration.
- Destructive changes use expand/contract over two releases (add column → backfill → switch → drop later).

## Messaging

Wolverine (ADR-0010) with a durable inbox and outbox in the `wolverine` schema. The Host calls `AddMessaging()`; ADR-0019 sets the handler shape.

- **Integration events** are `public sealed record`s in the Contracts' `Events/`, named in the past tense, implementing `IIntegrationEvent` (Kernel),
  or `IAuditFact` for an action the audit log records (see Audit facts). They evolve by addition only. A breaking change means a new event type.
  - Wolverine stores them as JSON (System.Text.Json, with strongly-typed ids as UUID strings). The first delivery hands the handler the published object,
    so only a message read back from the database shows a value that doesn't round-trip. Add a case for each new event to `IntegrationEventSerializationTests`,
    which fails until you do.
- **Publishing:** an aggregate calls `Raise(…)`, and `SaveChangesAsync` stores its events as envelope rows in the same transaction as the change.
  The interceptor that does it is on every `ModuleDbContext`.
  - Once the transaction commits, the events go to their queues and the aggregate forgets them.
  - A failed save stores nothing, and the aggregate keeps its events, so saving again publishes them once. That includes a concurrency conflict and an event that can't be serialized.
  - Only `SaveChangesAsync` publishes. A synchronous `SaveChanges` with events to store throws.
  - In your own transaction (`Database.BeginTransactionAsync`), the events wait for `CommitAsync`. A rollback drops them, and so does disposing the transaction without a commit.
    A synchronous `Commit` with events waiting throws before committing.
  - No `TransactionScope`: a save with events inside one throws, since the outbox can't see its commit.
  - No savepoints of your own in a module: not EF Core's (`CreateSavepointAsync`), ADO.NET's or a `SAVEPOINT` in SQL (`PersistenceTests`).
    Rolling back to one doesn't drop the events saved after it.
- **Modules don't use Wolverine directly** (architecture test): no `IMessageBus`, no envelope types, no `MessageTenantMiddleware` or `MessageOriginMiddleware`.
  `IMessageBus` would publish outside the business transaction, and Wolverine's tables hold every tenant's envelopes without row-level security.
- **Handlers** are public static adapters, the one exception to "implementation types are internal". The architecture test allows exactly this shape:

  ```csharp
  public static class VersionBecameEffectiveHandler
  {
      public static Task HandleAsync(VersionBecameEffective message, IServiceProvider services, CancellationToken ct) =>
          services.GetRequiredService<AssignReadings>().HandleAsync(message, ct);
  }
  ```

  - The adapter's only public members are `Task Handle(…)` or `Task HandleAsync(…)` methods with the parameters `(TEvent, IServiceProvider, CancellationToken)`,
    where `TEvent` is one concrete event. It has no fields. It's one line: the logic goes in the internal class it resolves, which the module registers.
  - Register the adapters with `services.AddMessageHandlers(typeof(<Name>Module).Assembly)`. Wolverine scans no other assembly.
  - Resolving services from `IServiceProvider` is for adapters only, and for the migration service, which opens a scope per module and per seeder.
    Everywhere else, take dependencies in the constructor.
- **Idempotent:** delivery is at-least-once, so a handler may run twice. Use natural keys or a processed-message check. Keep handlers small and retry-safe.
- **Tenant:** the handler runs in the tenant of the scope that saved its event. Its DbContext filters and stamps that tenant and sets it for row-level security.
  An event saved in a scope without a tenant is handled without one, so tenant-owned data stays out of reach.
  The tenant is the scope's, whatever the aggregate: a global aggregate saved during a request carries the request's tenant.
  That's right for an event about the request's own tenant (Tenancy's branding, E3). Before the first event about another tenant (the SaaS control plane),
  decide how it names the tenant it concerns (Phase 0 spec, Follow-ups).
- **Origin** (ADR-0022): the handler sees where the request that saved its event came from, through `IRequestOrigin` (Shared.Infrastructure, `Http`):
  the client's IP address, its `User-Agent` (cut to 512 characters), and the request's W3C trace id as the correlation id.
  - The tenant resolution middleware records it for each request. The outbox writes the address and the user agent as envelope headers
    and the trace id as the envelope's correlation id, and `MessageOriginMiddleware` restores them on the handler's scope.
    An event raised by a handler carries them on, and retries and replayed dead letters keep them.
  - An event saved outside a request, such as by a job, has no address or user agent.
  - Read the origin through `IRequestOrigin`, never from envelope headers. The address and the user agent are personal data:
    never in a log, a span, an exception message, an error response or an event's payload.
  - Behind a reverse proxy, the address is the proxy's until forwarded headers are configured (Phase 0 spec, Follow-ups).
- **Retries:** each handler has its own durable queue. A failing handler is retried alone: 100 ms, 1 s, then 10 s, 1 min and 5 min, and then it goes to `wolverine.wolverine_dead_letters`.
  A handler that throws `UnprocessableMessageException` (Shared.Infrastructure, `Messaging`) sends its message there at once, without retries.
  Throw it only when every attempt would fail the same way, as for an audit fact the log refuses. A message whose envelope tenant isn't a tenant id goes there at once too.
- **Storage:** the migration service creates the `wolverine` schema (`MessagingRegistration.CreateMessageStorageAsync`). The Host never creates or changes it,
  and it refuses to start when the schema is missing.
- **Tests:** an integration test per handler, with a real host (`TrackActivity(…).ExecuteAndWaitAsync(…)`). A missing registration only fails when the first message arrives.

## Audit facts

The audit log (ADR-0014) records the meaningful actions (`CLAUDE.md`, rule 5) from integration events that describe themselves (ADR-0022), hashed in the form of ADR-0023.

- An audited event implements `IAuditFact` (Audit.Contracts), which extends `IIntegrationEvent`:

  ```csharp
  public sealed record TenantBrandingChanged(TenantId TenantId, TenantBranding Before, TenantBranding After, UserId ChangedBy, DateTimeOffset OccurredAt) : IAuditFact
  {
      public Guid FactId { get; init; } = Guid.CreateVersion7();
      string IAuditFact.Action => "tenancy.branding.changed";
      AuditSubject? IAuditFact.Subject => new("tenant", TenantId.ToString(), After.DisplayName);
      object? IAuditFact.Data => new { Before, After };
      UserId? IAuditFact.Actor => ChangedBy;
      TenantId? IAuditFact.ConcernedTenant => TenantId;
  }
  ```

  - `FactId` is public, so it's stored with the event: it becomes the entry's id, and a fact delivered again is appended once. Only tests set it.
    Never copy an audited event with `with`: the copy keeps the `FactId`, so the log appends only the first of the two and logs an error.
    Create each event with its constructor.
  - Every other member except `OccurredAt` is explicit, so that the description stays out of the event's JSON (`IntegrationEventSerializationTests`).
  - `Action` is `<module>.<resource>.<verb>` in the past tense, lowercase, at most 100 characters. It keeps its meaning once shipped.
  - `Subject` names what it happened to: a type, the id as a string (ids in lowercase, as `ToString()` writes them), and optionally its name at the time.
    The type and the id are keys the code defines, at most 100 characters each, never user input: a name goes in the display, which the log cuts to fit.
  - `Actor` is the user who did it, `null` for the system itself; `OnBehalfOf` (`null` by default) the user they acted for.
    The audit log reads the actor's display name itself (`IIdentityQueries.FindDisplayNameAsync`), so the data doesn't carry it.
  - `ConcernedTenant` (`null` by default) is the tenant the event names, when it names one: handled in another tenant, the fact goes to the dead letters.
  - `Data` is an object, written as JSON: camelCase names, ids as UUID strings, enums as camelCase names, and `null` as `{}`.
    `long`, `ulong`, `decimal`, `Int128`, `UInt128` and `BigInteger` are written as strings, by type: the canonical form refuses a number with more digits
    than a double keeps (ADR-0023). So never carry an exact value, such as an amount, in a `double`. NaN and infinities are refused, and NUL characters removed.
    The data is hashed for good: it evolves by addition only, like the event.
- The Audit module's `AuditFactHandler` (`Features/AppendFact`) has one line per audited event, and the Audit module references the event's Contracts:

  ```csharp
  public static Task HandleAsync(TenantBrandingChanged message, IServiceProvider services, CancellationToken ct) =>
      services.GetRequiredService<AppendAuditFact>().HandleAsync(message, ct);
  ```

  `AuditArchitectureTests` fails while an `IAuditFact` has no line, or a line takes an event that isn't one.
- The audit log's page names each action, and says what its data holds (`web.md`). `AuditActionMessagesTests` fails for an action without its message in the three languages,
  or a message whose action is gone. A new member of `Data` shows only once `AuditDetails.tsx` knows it, and no test asks for it.
- `AppendAuditFact` appends in the tenant the event was saved in, with its request's origin (`IRequestOrigin`) and `recorded_at` from `TimeProvider`:
  - in one transaction under READ COMMITTED, it takes `pg_advisory_xact_lock(hashtextextended('audit:' || tenant_id, 0))`, looks for the `FactId`,
    then reads the tenant's last link and chains the entry (`AuditEntry.Chain`). A snapshot taken before the lock (REPEATABLE READ) would number two entries the same;
  - it cuts the display names, the user agent and the correlation id to their column, never inside a surrogate pair, and removes their NUL characters,
    which Postgres refuses. The action and the subject's type and id are never cut: cut, they would name something else;
  - a fact it can never append throws `UnprocessableMessageException`, so it goes to the dead letters without retries:
    - one published without a tenant, or in another tenant than its `ConcernedTenant`;
    - one without a `FactId`, or whose members throw when read (an event read back without a property);
    - an action, subject type or subject id longer than its column or with a NUL character, or an empty actor id;
    - data that isn't a JSON object, or that the canonical form refuses.

    Any other failure, such as a lost connection, is retried, each attempt in a new scope. The error log and the exception carry the fact's id, its action
    and the reason, never an inner exception, whose message could quote the data.
- Tests: the event's Contracts unit test checks what it says (action, subject, data, actor, tenant), and its integration test appends a real entry,
  so that a shape the log refuses shows up before it ships (ADR-0023; `AuditFactTests`, `UserSignInTests`). The integration test checks the stored data:
  a Contracts test that writes the data with `JsonSerializerOptions.Web` writes `long`, `decimal` and enums otherwise than the log does.

## Observability

OpenTelemetry (C7) is set up by `AddServiceDefaults`, for the Host and the migration service. The AppHost points it at the Aspire dashboard.

- `tenant.id` and `user.id` (`TelemetryAttributes`) are on the spans: the tenant resolution middleware tags the request's span, from `SgcClaimTypes.UserId`
  for the user, and Wolverine tags each handler's span. Every log record copies them from the nearest span that has them (ADR-0005).
- Never put personal data or document content in a span or a log (see C# style). That's why the ASP.NET Core instrumentation's
  `user_agent.original` tag is removed from request spans (`ServiceDefaultsTests`). Keep `Microsoft.AspNetCore.DataProtection` at Warning or above:
  its Debug log shows each key's XML, which holds the key itself. Never set Npgsql's `Include Error Detail` outside Development:
  Npgsql's spans and the logs carry exception messages, and with it a `PostgresException`'s detail carries row values.
- A library that publishes its own `ActivitySource` or `Meter` is added to `ServiceDefaultsExtensions.Sources` or `Meters`.
- Npgsql commands without a parent span (background polling) aren't recorded. Work that runs outside a request or a message, such as a job,
  starts a span from `SgcTelemetry.Source` so that its queries are, as each migration run does.
- `/health/live` is the process alone. `/health/ready` runs every registered health check: register a check for each dependency the Host can't serve without.

## Image

The root `Dockerfile` (I6) builds two images from one build: `sgc`, the Host with the SPA in `wwwroot`, and `sgc-migrations`, the migration service.
`deploy/container/smoke-test.sh` runs them on Postgres and checks them over HTTP. CI's `container` job runs it whenever a file the build reads changes:
the backend, the web app, `deploy/`, `global.json`, `.editorconfig`, `LICENSE`, the `Dockerfile`, `.dockerignore` or the workflows.

- The base is `aspnet:<version>-noble-chiseled-extra`, pinned by version and digest: no shell, no package manager, the non-root user `app`.
  The `-extra` variant (B8) has the time zones' data, which reads the zone a request names (see Endpoints), and ICU.
  The Host refuses to start without the data (`AddTimeZoneDataCheck`, before any hosted service starts), so an image without it fails the smoke test.
  .NET still runs with invariant globalization, which the Dockerfile sets (`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT`), as the plain variant did:
  format and parse with `CultureInfo.InvariantCulture`, and keep instants in UTC. A feature that needs a language's formats on the server (emails, reports)
  turns it off, and checks that nothing else depended on it.
- The smoke test runs the Host with a read-only file system (`--read-only`, a tmpfs on `/tmp`), without any Linux capability (`--cap-drop ALL`,
  `no-new-privileges`). Write nothing to disk: state goes to Postgres.
- The image's `HEALTHCHECK` runs `dotnet Sgc.Host.dll --health-check` (`HealthCheckCommand`, ServiceDefaults), which asks `http://127.0.0.1/health/live`
  on the first port of `ASPNETCORE_HTTP_PORTS`, never through a proxy, and exits. Program.cs handles it first, before building anything.
  Change the port with that variable, not `ASPNETCORE_URLS`. Host filtering runs before the health endpoints, so a restricted `AllowedHosts` keeps `127.0.0.1`.
- The published output is trimmed by `Directory.Build.props`: libraries' satellite assemblies only in `en`, `fr` and `ht`, no XML documentation, and
  `PrunePackageReference` for what WolverineFx.EntityFrameworkCore and JasperFx.RuntimeCompiler declare without loading it (EF Core Design,
  the `Microsoft.CodeAnalysis` bundle). `PackageTests` fails when they come back in the Host or the migration service.
  A prune changes the lock files only with `dotnet restore --force-evaluate`. Weasel loads NetTopologySuite when it starts, so that one stays.

## Tests

- xUnit v3 with its own `Assert` (no assertion library, rule 7), NSubstitute, Testcontainers (PostgreSQL with the pgvector image).
  Each integration test gets its own empty database from `PostgresFixture.CreateDatabaseAsync` (no Respawn).
- Unit test domain rules. Integration test each endpoint for: happy path, **403** without permission, **404** across tenants, **400** on invalid input.
- An endpoint's own tests use `ApiHost`. What only the Host's wiring decides goes in `RealHost/`, on `HostFactory` (Mvc.Testing, I2):
  the pipeline's order and environments (`HostPipelineTests`), every endpoint's permission and validators (`EndpointAuthorizationTests`),
  Data Protection and the served OpenAPI document (`HostServicesTests`), a flow across modules (`AuditFlowTests`), and the SPA's pages (`WebAppTests`).
  `HostFactory` serves no SPA, whatever the Host's own `wwwroot` holds, unless a test gives it a `TestWebRoot`.
  `HostFactory` migrates every module the Host references, as the migration service does.
  Each `HostFactory` starts a whole Host, so add a case to these rather than a test per endpoint.
- `ApiHost.SendAsync` writes a body with `JsonSerializerOptions.Web`, which doesn't know the strongly-typed ids: send an id as its `Guid` (`parentId = unit.Value`).
  A body that is already `HttpContent`, such as a `MultipartFormDataContent`, goes as it is. To read the 413 of a request over the server's limit,
  send it with `Expect: 100-continue` (`headers: headers => headers.ExpectContinue = true`): without it, the client meets the closed connection.
- What a list reads once per page is tested by counting statements: `SqlStatements` (Sgc.IntegrationTests) counts those a Host sends.
- Each audit fact is its own message, so facts saved a few milliseconds apart may be appended in either order: sort entries by `OccurredAt` to check a sequence.
- Name tests by behavior: `Submit_WhenVersionIsNotDraft_ReturnsNotEditable`.

## Banned (ADR-0015)

MediatR, AutoMapper, MassTransit, FluentAssertions, Moq, Duende packages, and any package not checked against the license policy.
`PackageTests` fails on the listed ones, at any version and with their families (`MediatR.*`), in any project's `packages.lock.json` or in `Directory.Packages.props`.

Few dependencies (`CLAUDE.md`, rule 7): no package for what the BCL or a short helper does. That means hand-written mapping (no Mapster),
our own `Result`/`Error` type (no FluentResults or ErrorOr), our own request validators (no FluentValidation), and the BCL's `ThrowIf…` guards (`ArgumentNullException.ThrowIfNull`, `ArgumentOutOfRangeException.ThrowIfNegative`…), not guard libraries.
