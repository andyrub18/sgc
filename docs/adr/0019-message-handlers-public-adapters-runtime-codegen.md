# ADR-0019: Message handlers are public adapters, compiled at runtime

- **Status:** Accepted
- **Date:** 2026-12-07
- **Deciders:** Project owner
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md) (amended: rule 4), [ADR-0005](0005-multi-tenancy-shared-database-rls.md) (amended: global tables),
  [ADR-0010](0010-domain-events-outbox-wolverine.md), [ADR-0015](0015-dependency-licensing-policy.md), [Phase 0](../phases/00-foundations.md) tasks C5, I1 and I6

## Context

- **ADR-0002, rule 4:** a module's implementation types are `internal`. Only `<Name>Module.cs` and the Contracts are public, and an architecture test enforces it.
- **ADR-0010:** modules react to each other's integration events through Wolverine handlers. Each handler is idempotent, runs in the tenant
  its event was raised in, and is retried and then dead-lettered when it fails.
- **Wolverine handles only public types.** For each handler, Wolverine generates C# code that opens the scope, runs the middleware and calls the handler.
  It then compiles that code into an assembly of its own. Its discovery skips non-public classes, and `IncludeType` refuses them
  ("Handler types must be public, concrete, and closed"). So the middleware that the generated code calls must be public too.
- **Several modules will handle the same event.** For example, when a version becomes effective, Compliance assigns readings, Search reindexes and Notifications sends emails.
  By default, Wolverine runs all the handlers of a message in one chain, so one failure retries all of them, and Notifications' email goes out again when Search fails.
- **The tenant must reach the handler's DbContext.** A middleware sets the tenant from the envelope on the message's scoped `TenantContext`.
  The handler's DbContext must read that same instance (ADR-0005).
  When a handler takes the scope's `IServiceProvider`, Wolverine resolves every scoped service of the message from that one scope.
  Wolverine's default `ServiceLocationPolicy` refuses such a handler (`InvalidServiceLocationException`), and that exception can't be allow-listed per type.
- **Wolverine 6 no longer compiles its generated code at runtime by default.** An application either adds `WolverineFx.RuntimeCompilation`,
  or writes the code ahead of time (`codegen write`) and commits it.

## Decision

**A module handles an integration event with a public static `*Handler` adapter. The adapter takes the event, the message's `IServiceProvider`
and a `CancellationToken`, and hands the event to internal code. Wolverine compiles its generated code at runtime.**

### The adapter

```csharp
// Modules/Compliance/Sgc.Modules.Compliance/Features/AssignReadings/VersionBecameEffectiveHandler.cs
public static class VersionBecameEffectiveHandler
{
    public static Task HandleAsync(VersionBecameEffective message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AssignReadings>().HandleAsync(message, ct);
}
```

- **The adapter's shape** is checked by an architecture test (`MessageHandlerAdapters`, task I1). The test exempts from rule 4 exactly the classes that are:
  - a `public static class` whose name ends in `Handler`;
  - with only public `Task Handle(…)` or `Task HandleAsync(…)` methods;
  - whose parameters are `(TEvent, IServiceProvider, CancellationToken)`, where `TEvent` is one concrete public `IIntegrationEvent`,
    not a base type or the interface itself. Other rules keep it in a Contracts project.

  No other public member, no constructor, no field. The code it calls is internal, registered by the module, and holds the logic.
  The adapter is one line.
- **It's static, not a sealed class with constructor injection.** A public constructor can't take internal types, so constructor injection would turn the module's services public.
- **Registration:** a module adds its adapters with `services.AddMessageHandlers(typeof(<Name>Module).Assembly)`. Wolverine scans no other assembly
  (`ExtensionDiscovery.ManualOnly`, and the application assembly is Shared.Infrastructure, which holds no handlers).
- **Each handler has its own durable local queue and its own retries** (`MultipleHandlerBehavior.Separated`):
  - two quick retries (100 ms, 1 s);
  - then three scheduled ones (10 s, 1 min, 5 min), during which the message waits in the database;
  - then the dead-letter table.

  A failing handler never runs another handler of the same event again.
- **Service location is allowed** (`ServiceLocationPolicy.AlwaysAllowed`), because the adapter's `IServiceProvider` parameter is the design.
  Wolverine then resolves every scoped service of the message from that one scope, so the `TenantContext` that `MessageTenantMiddleware` sets is the instance
  the handler's DbContext reads. An integration test checks this through the query filter, row-level security and the tenant stamped on save.
- **Public shared middleware:** `MessageTenantMiddleware` (Shared.Infrastructure) is public because the generated code calls it.
- **Modules don't use Wolverine directly.** An architecture test keeps every Wolverine type, and `MessageTenantMiddleware`, out of module code.
  A module publishes by raising events on its aggregates and handles them through its adapters. Used directly, Wolverine would publish outside the business transaction
  (`IMessageBus`), read every tenant's envelopes, or set any tenant on a scope.
- **Wolverine's tables are global**, an addition to ADR-0005's list of global tables. The `wolverine` schema holds every tenant's envelopes, with the tenant inside each serialized envelope:
  no `tenant_id` column and no row-level security. Every module's DbContext maps the envelope tables, because the outbox inserts rows through it,
  but only Wolverine reads them: module code never uses their types (the architecture test above) or queries the schema (ADR-0002, rule 2).

### Runtime compilation

- `WolverineFx.RuntimeCompilation` 6.67.1 (MIT). It adds `JasperFx.RuntimeCompiler` (MIT) and Roslyn's scripting packages (MIT). All three comply with ADR-0015.
- Wolverine generates and compiles a handler's code in memory the first time a message of that type arrives. Nothing is written to disk or committed.
- I6 revisits this with the container image: pre-generated code would avoid the compile delay and leave Roslyn out of the image.

## Consequences

### Positive

- A module's logic stays internal. Its public surface grows only by one-line adapters whose signatures show nothing but a Contracts event and framework types.
- A failure in one module's handler never makes another module's handler run again. So Notifications' handler, for instance, doesn't send its email twice.
- The tenant is restored in one place, the middleware, before any scoped service is built, and a test covers it.
- Wolverine is confined to Shared.Infrastructure: modules see only `AggregateRoot`, `IIntegrationEvent` and the adapter shape.
- A new handler is one class. No generated code has to be regenerated, committed or checked in CI.

### Negative / costs

- Rule 4 has an exception. The architecture test checks the adapter's shape, but not the size of its body: keeping logic out of adapters is a review rule.
- The adapter's dependencies are in its body, not its signature. Wolverine can't check them at startup, so a missing registration fails on the first message,
  goes through the retries and ends in the dead-letter table. The `/add-feature` skill asks for an integration test of each handler.
- `AlwaysAllowed` applies to the whole application, so Wolverine no longer warns about service location anywhere. Only the adapters are handlers, and the architecture test keeps them so.
- Roslyn is in the runtime image, and the first message of each type waits for its handler's code to compile. That delay isn't measured yet.
  Roslyn would be there anyway: `WolverineFx.EntityFrameworkCore` itself declares Roslyn's workspace packages and EF Core Design.
  With Wolverine, the Host's lock file goes from 16 to 67 packages (all MIT, Apache-2.0, BSD-3-Clause or PostgreSQL).
- Wolverine's tables are the one place where every tenant's data sits without row-level security, so `sgc_app` can read all of it there.
  Only the architecture test and code review keep module code away from it. The dead-letter page (Phase 5) must filter by each envelope's tenant.
- Wolverine must see every message type it handles as public. Integration events are, since they live in Contracts.
  A module's own messages, such as the scheduled timers of Phase 3 (approval deadlines, effective dates, reminders), would have to be public too, and the adapter rule accepts only `IIntegrationEvent`.

### Follow-ups

- [x] ADR-0002 and ADR-0005 status lines: amended by this ADR.
- [x] Architecture tests for the adapter shape and for modules not using Wolverine directly. The rules exclude the `JasperFx.Generated` namespace,
  whose internal types the JasperFx source generator emits into every project that references Wolverine.
- [x] `.claude/rules/backend.md` and the `/new-module` and `/add-feature` skills describe the adapter.
- [ ] I6: measure the first-message delay and the memory that runtime compilation costs. Consider pre-generated code (`TypeLoadMode.Static`) and leaving Roslyn and EF Core Design out of the image.
- [ ] Phase 3: decide how a module's own scheduled messages are typed and handled, before the first timer.
- [ ] Phase 5: the dead-letter admin page shows each tenant only its own envelopes.

## Alternatives considered

| Option | Why not |
| --- | --- |
| One public dispatcher in Shared.Infrastructure that calls internal `IIntegrationEventHandler<T>` implementations | No exception to rule 4, but all the handlers of an event share one chain. One failure retries every handler, so an email can go out twice. Giving each one its own queue would mean rewriting Wolverine's routing |
| Public `sealed` handler classes with constructor injection | A public constructor can't take internal types, so the module's services would have to become public |
| `InternalsVisibleTo` for the generated code | Discovery skips non-public types whatever the assembly attributes say, and the generated assembly's name is a Wolverine internal, not a supported contract |
| Pre-generated code (`codegen write`, committed, with a CI drift check) | No compile delay and no Roslyn at runtime, but one more step after each handler change and one more CI check. Revisited at I6 |
| Revisit Wolverine and write our own outbox on EF Core | Reopens ADR-0010. Durable queues, retries, dead letters and scheduled messages would be ours to write and maintain |
