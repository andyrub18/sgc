---
name: add-feature
description: Implement one end-to-end vertical slice (a use case) across backend and web following SGC's ADRs — domain change, endpoint with authorization and validation, persistence and migration, integration events and audit, tests, regenerated API client, UI with FR/HT/EN strings. Use when implementing a phase task that adds or changes user-facing behavior.
argument-hint: <phase task id or short description>
---

# Implement feature: $ARGUMENTS

## 0. Frame it

- Find the task in the current phase spec (`docs/phases/`). Restate its acceptance criteria and the ADRs it names.
  If it isn't in the spec, ask whether it belongs to this phase before writing code.
- Identify the owning module and any Contracts you need from other modules.

## 1. Plan (show it to the user before coding if more than a couple of files change)

The files to add or change, the tests to write, the migrations, the events, the permission used, and the UI routes and components.

## 2. Backend

1. **Domain:** add the behavior as an aggregate method that enforces its invariants and raises events (`Raise(…)`; aggregates derive from `AggregateRoot`).
   Write the unit tests first (happy path and each rule violation).
2. **Persistence:** entity configuration and a migration. New tenant-owned tables call `EnableTenantRls`. Read the generated SQL.
3. **Endpoint** in `Features/<UseCase>/`:
   - request/response records and an `IRequestValidator<TRequest>` for the request's shape;
   - the handler, with `.RequirePermission(...)` and a resource-level `IAuthorizationService` check where a specific resource is involved;
   - expected failures as `Result`/`Error`, with each new error or validation code added to the module's `<Module>Errors` list,
     returned with `error.ToProblem()`, and OpenAPI metadata (`Produces`, `ProducesProblem`).
   - Lists: server paging, a capped `pageSize`, and the permission predicate **in SQL**.
4. **Side effects:**
   - integration events for other modules: a `public sealed record` in the Contracts' `Events/` implementing `IIntegrationEvent`, raised by the aggregate.
     `SaveChangesAsync` puts it in the outbox in the same transaction. Never publish through `IMessageBus`;
   - an audit fact (`IAuditFact`) if the action is security-, configuration-, lifecycle-, decision- or export-related;
   - reacting to another module's event: a public static `<Event>Handler` adapter in the reacting use case's folder, whose one-line
     `HandleAsync(TEvent, IServiceProvider, CancellationToken)` resolves an internal class that holds the logic (`backend.md`, Messaging; ADR-0019).
     The internal class is idempotent: delivery is at-least-once.
5. **Integration tests:** 200/201 happy path, **403** without permission, **404** for another tenant's resource, **400** on invalid input, and the audit entry if one is expected.
   For each handler: it runs in the event's tenant, and running it twice changes nothing more than running it once.

## 3. API client

Build the backend: the Host's build writes the OpenAPI document to `backend/artifacts/openapi/v1.json`. Then run `npm --prefix web run api:gen`.
Commit both the document and the regenerated `web/src/api/schema.d.ts`.

## 4. Web

1. In `web/src/features/<feature>/`, write query-key factories and hooks, then the components. Forms use TanStack Form with a zod schema mirroring the validator.
2. Routes: add or extend a TanStack Router file route under `_main`, and hide actions the user lacks permission for (the API still enforces it).
3. Strings: every one comes from `m.<key>()` and is added to `fr.json`, `ht.json` and `en.json`. Note the drafted HT strings for review.
   That includes a message for each new `Error` code and module validation code, because the server sends codes, not text.
4. Styling: tokens only (no raw hex), responsive, accessible (labels, focus, keyboard).
5. Component tests for non-trivial behavior (validation, permission-dependent rendering).

## 5. Gates (all must pass; report the actual output)

```text
dotnet build backend/Sgc.slnx
dotnet test backend/Sgc.slnx
npm --prefix web run check
npm --prefix web run typecheck
npm --prefix web run test
npm --prefix web run build
```

## 6. Close out

- Tick the task in the phase spec. Add any out-of-scope discoveries to its *Follow-ups*.
- For larger changes, run the `architecture-reviewer` and `i18n-reviewer` subagents on the diff and address their blockers.
- Final report:
  - what changed (by layer);
  - the tests added;
  - the gate results;
  - **Creole review needed**: the list of HT keys;
  - open questions.
