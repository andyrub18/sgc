# ADR-0022: Audit facts are integration events, with the request's origin on the envelope

- **Status:** Accepted, amended by [ADR-0023](0023-audit-chain-canonical-form.md) (big and exact numbers in a fact's data are written as strings)
- **Date:** 2026-12-09
- **Deciders:** Project owner
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md), [ADR-0005](0005-multi-tenancy-shared-database-rls.md), [ADR-0010](0010-domain-events-outbox-wolverine.md),
  [ADR-0014](0014-tamper-evident-audit-log.md), [ADR-0019](0019-message-handlers-public-adapters-runtime-codegen.md), [Phase 0](../phases/00-foundations.md) tasks F2a, F2b and F3

## Context

- **ADR-0014** says that modules publish audit facts as integration events through the outbox, and that the Audit module appends them to a per-tenant hash chain.
  It doesn't say:
  - how a module describes a fact for the log (its action, subject, data and actor);
  - how the appender avoids chaining the same fact twice;
  - how the request's IP address, user agent and correlation id reach the handler. They are columns of `audit.entries`, but the handler runs later, outside the request.
- **The facts so far:** `UserSignedIn` and `UserSignedOut` (`Identity.Contracts`) and `TenantBrandingChanged` (`Tenancy.Contracts`) exist for the audit log, and nothing handles them yet.
  Later phases add many more, such as the document lifecycle, workflow decisions, acknowledgements and exports. Other modules will handle most of them too:
  when a version becomes effective, Compliance assigns readings and Audit records it.
- **ADR-0019:** a handler is a public static adapter whose methods each take one concrete event. Modules never use Wolverine types, so they can't read an envelope.
- **Delivery is at least once** (ADR-0010). An entry can't be changed or removed once appended (task F1: the Host's rights and a trigger),
  so a duplicate can't be cleaned up later. The appender computes the hash before the insert.
- **Contracts dependencies:** every Contracts project may use `UserId`, so `Identity.Contracts` references no other module's Contracts (`backend.md`).
  An interface in `Audit.Contracts` whose actor is a `UserId`, implemented by Identity's events, would make `Identity.Contracts` and `Audit.Contracts` reference each other.
- **What already travels with a message:** the outbox writes the saving scope's tenant on each envelope, and `MessageTenantMiddleware` restores it before the handler runs
  (ADR-0005, ADR-0019). Wolverine also writes the current trace id on each envelope as its correlation id, and the handler's span continues that trace (task C7, `OutboxTests`).
  That trace id is the `traceId` of every error response (task C4).

## Decision

**An audited fact is an integration event that implements `IAuditFact`, which describes it for the log and carries the fact's own id.
The request's IP address and user agent travel on the envelope as the tenant does, and the request's trace id is the entry's correlation id.**

### The fact

`Audit.Contracts` declares the interface:

```csharp
public interface IAuditFact : IIntegrationEvent
{
    Guid FactId { get; }                     // UUIDv7, created with the event: the entry's id
    string Action { get; }                   // "<module>.<resource>.<verb>", such as "tenancy.branding.changed"
    AuditSubject? Subject { get; }           // what it happened to
    object? Data { get; }                    // details, stored as a JSON object ({} when null)
    UserId? Actor { get; }                   // who did it, or null for the system
    UserId? OnBehalfOf => null;              // the user the actor acted for (delegations)
    DateTimeOffset OccurredAt { get; }
    TenantId? ConcernedTenant => null;       // the tenant the fact is about, when it names one
}

public sealed record AuditSubject(string Type, string Id, string? Display = null);
```

The event implements it, mostly with explicit interface members:

```csharp
public sealed record TenantBrandingChanged(
    TenantId TenantId, TenantBranding Before, TenantBranding After, UserId ChangedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "tenancy.branding.changed";

    AuditSubject? IAuditFact.Subject => new("tenant", TenantId.ToString(), After.DisplayName);

    object? IAuditFact.Data => new { Before, After };

    UserId? IAuditFact.Actor => ChangedBy;

    TenantId? IAuditFact.ConcernedTenant => TenantId;
}
```

- **The publishing module describes its facts.** Explicit members don't appear in the event's JSON, so other handlers see only the event's own properties.
  An action keeps its meaning once shipped, and a fact's data evolves by addition, like the event (ADR-0010): both are hashed into the chain for good.
- **`FactId`** is a UUIDv7, created with the event. It's a public property, so it's stored in the event's JSON and a message read back from the database keeps it.
  The entry's `id` is the `FactId`. Under the per-tenant advisory lock, the appender first looks for that id, and a fact already appended changes nothing.
- **`ConcernedTenant`:** when the fact names a tenant other than the one its handler runs in, it can't be appended to the right chain.
  The appender refuses it with a public Shared exception for messages that can't succeed, which Wolverine moves to the dead letters without retrying.
- **The Audit module's adapter**, `AuditFactHandler`, has one `HandleAsync` per audited event, since ADR-0019 requires concrete event types.
  Each one hands the fact to the internal appender. An architecture test fails when a Contracts event that implements `IAuditFact` has no such method.
- **The actor's display name** comes from Identity's `IIdentityQueries` when the entry is appended.

### `UserId` moves to the Kernel

- `UserId` moves from `Identity.Contracts` to `Sgc.Shared.Kernel`. Like tenant ids, user ids appear in every module's contracts,
  and `TenantId` already sits in the Kernel among the primitives that ADR-0002 gives it. Only the namespace changes: the type, its JSON and its column stay the same.
- `Audit.Contracts` references only the Kernel, so every Contracts project may reference it, Identity's included.
  That rule replaces `backend.md`'s rule that `Identity.Contracts` references no other module's Contracts.

### The request's origin

- **Capture:** Shared.Infrastructure records each request's client IP address (`HttpContext.Connection.RemoteIpAddress`) and its `User-Agent` header in a scoped `IRequestOrigin`.
- **Carry:** the outbox writes them as headers of each envelope it stores, next to the tenant. Wolverine stores the headers with the envelope, so retries and replays keep them.
- **Restore:** the message middleware that restores the tenant sets them on the handler's scope.
  An event raised by a handler carries them on, so a chain of events keeps the origin of the request that started it.
  An event saved outside a request, by a job for example, has no origin.
- **Correlation id:** the request's W3C trace id, which Wolverine already writes on each envelope (`Envelope.CorrelationId`). The middleware restores it into `IRequestOrigin` too.
  It's also the `traceId` of error responses, so a user's error report leads to the audit entries and the logs of the same request.
- Modules read `IRequestOrigin`, never envelope headers (ADR-0019). Only the Audit module needs it today.

## Consequences

### Positive

- The module that knows a fact describes it, and the Audit module stays generic. Auditing a new fact means implementing `IAuditFact` and adding one adapter line,
  and the architecture test catches a missing line.
- One change raises one event: a business event that other modules handle is also the audit fact, with no second event to keep in step.
- A redelivered fact can't reach the chain twice, and it ends as a no-op rather than a failed retry.
- Domain methods take no HTTP details, and events carry no IP address or user agent. Personal data stays out of the payloads that every handler receives.
- The correlation id costs nothing new, and it links each entry to its trace, its logs and any error the user saw.

### Negative / costs

- The Audit module references the Contracts of every module that publishes facts, for its adapter's signatures. ADR-0002 allows it.
- Moving `UserId` touches about 20 files once, for their namespaces.
- The IP address and user agent sit in Wolverine's tables until the envelope is handled and purged, and in the dead letters.
  Those tables have no row-level security (ADR-0019).
- Every envelope carries the two headers, whether or not an audit handler reads them.
- Behind a reverse proxy, `RemoteIpAddress` is the proxy's address, until the deployment configures forwarded headers.
- Action names and data shapes become permanent once an entry hashes them.

### Follow-ups

- [ ] `.claude/rules/backend.md`: the `IAuditFact` rules, the Contracts rule for `Audit.Contracts`, and `IRequestOrigin`.
- [ ] Phase 0: move `UserId` to the Kernel, then F2a (the request's origin), F3, and F2b (`IAuditFact`, the three events, the appender).
- [ ] Deploy work: forwarded headers from trusted proxies only, so that the IP address is the client's.
- [ ] Phase 5: the dead-letter page shows the IP address and user agent of envelopes only to the tenant they belong to.

## Alternatives considered

| Option | Why not |
| --- | --- |
| A generic `AuditFactRecorded` event in `Audit.Contracts`, raised next to the business event | No dependency cycle, and one handler. But each audited change raises two events, which can drift apart, or be raised one without the other |
| The Audit module maps each event to an entry | The Audit module would hold every module's audit wording and grow with each feature, while the publishing module knows its facts best |
| `IAuditFact` with a `Guid` actor, keeping `UserId` in `Identity.Contracts` | No move, but it drops the strongly-typed id where a wrong id is permanent |
| Wolverine's envelope id as the idempotency key | Ties the log's identity to Wolverine and needs a Shared accessor for the id. A fact published again gets a new id, and envelope ids would have to be configured as UUIDv7 |
| The IP address, user agent and correlation id as fields of each event | Personal data in every payload that every handler receives, and domain methods would take HTTP details |
