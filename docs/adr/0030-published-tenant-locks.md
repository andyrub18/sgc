# ADR-0030: A module may take another module's tenant lock, by its published name

- **Status:** Accepted
- **Date:** 2026-12-25
- **Deciders:** Project owner
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md) (amended: rule 2, how modules work together), [ADR-0004](0004-postgresql-single-datastore.md),
  [ADR-0010](0010-domain-events-outbox-wolverine.md), [ADR-0028](0028-permission-reach-and-built-in-tenant-admin.md) (last-admin protection),
  [Phase 1](../phases/01-organization-and-access.md) task D5

## Context

- **ADR-0002 gives modules two ways to work together:** queries through Contracts interfaces, and reactions through integration events.
- **ADR-0028 has a rule that two modules can break.** A tenant always keeps one Tenant Admin assignment made directly to an active user, without an end date.
  Access refuses to revoke the last one. Identity refuses to deactivate the user who holds it, after asking Access.
- **Asking isn't enough.** A tenant has two Tenant Admins, Marie and Jean. At the same moment, one request revokes Marie's role (Access) and another deactivates Jean (Identity).
  Each reads what has committed, sees that the other administrator still counts, and passes. Nobody is left, and nobody in the tenant can repair it (ADR-0028).
- **An event comes too late.** It leaves once the change has committed, and the refusal must come before.
- **The two writes share no transaction.** Each module has its own `DbContext`, so its own connection.
- **Inside a module, the problem is solved already.** Writes that such a rule concerns first take a lock of the tenant, then read, decide and save: `organization.structure`,
  `access.roles`, `identity.users`. It's a Postgres advisory lock: a key hashed from a name and the tenant, which belongs to the database and to no table.
  Any connection to the database can take it, with nothing but the name.

## Decision

**When a rule that must refuse a change can be broken by the writes of two modules, one of them takes the other's tenant lock in its own transaction,
by the name that the other's Contracts publish.**

### When

- All three hold: the module must refuse before it commits, the decision reads the other module's state, and a write of the other module at the same moment could make it wrong.
- Otherwise ADR-0002 stands: a query to read, an event to react.

### How

- **The owner publishes the name** as a constant of `<Name>Locks` in its Contracts (`AccessLocks.Roles`, `"access.roles"`), with what the lock protects and who else takes it.
  It publishes a name only when another module needs it. Its own writes take the lock by the same constant.
- **The other module takes it with `LockTenantAsync`** (`Sgc.Shared.Infrastructure`), in its own transaction, for the current tenant. Postgres releases it when the transaction ends.
- **Then it asks the owner's query interface,** decides, saves and commits. The query runs on the owner's connection, so it doesn't see what the caller hasn't committed.
- **It takes its own lock first, then the other module's.** Two modules never take each other's locks: with one order for each pair, they can't deadlock.
- **Only advisory locks.** A module never locks another module's tables or rows, and never reads them. The rest of ADR-0002's rule 2 is unchanged.
- **`.claude/rules/backend.md` lists every use, with its order.** A new use that follows this ADR needs no other ADR.

The first use is Identity's deactivation (Phase 1 task D5): `identity.users`, then `access.roles`, then `HoldsLastTenantAdminAssignmentAsync`.
In the example above, the second request waits for the first to commit, sees what it changed, and is refused.

## Consequences

### Positive

- The rule holds whichever request comes first, and the refused administrator gets a clear message, not a tenant without an administrator.
- Module boundaries stay as they are: one constant is added to the Contracts, and no table, transaction or `DbContext` is shared.
- No new infrastructure. It works the same on-premise and in SaaS, with several instances of the Host, since the lock is in the one database (ADR-0004).

### Negative / costs

- **Nothing catches a forgotten lock.** The architecture tests check references, not this. Each use needs an integration test that runs the two writes at the same moment.
- **Nothing enforces the order either.** If two modules took each other's locks, Postgres would abort one of two requests that wait for each other. The list in `backend.md` is the guardrail.
- **The two modules' writes wait for each other,** within one tenant. A deactivation holds up the tenant's changes to roles and role assignments until it commits, and the reverse.
  Such a transaction makes no outside call, to Keycloak or anything else.
- **A request holds two connections** while it asks the owner's query.
- **It works because the modules share one database.** If one were ever moved to its own, each use would need another design.

### Follow-ups

- [x] On acceptance: ADR-0002's status line and the index say "amended by ADR-0030".
- [ ] Once D5 is merged: `.claude/rules/backend.md` (Persistence) and the comment on `LockTenantAsync` name this ADR.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Ask the other module's query, without a lock | The two requests of the example both pass. It's rare, but the tenant then needs an operator to repair it |
| React afterwards: an event tells Access that a user was deactivated, and it undoes the change if no Tenant Admin is left | The administrator was already told it worked. The tenant has no administrator until the handler runs, which can be minutes if it's retried. Undoing needs its own events, audit entries and message |
| A Contracts method that takes the lock for the caller | The lock must be taken on the caller's connection, and Contracts reference no `DbContext`. Taken on the owner's connection, it would need a second transaction, kept open until the caller's commits |
| `SERIALIZABLE` transactions, which refuse such pairs without a lock | Postgres compares what each transaction itself read and wrote. Here the reads run on the other module's connection, in another transaction, so it wouldn't see the conflict. Every write would also need a retry |
| One lock per tenant for every module | No name to publish and no order to keep, but unrelated writes would wait for each other: an import of the org chart would hold up invitations and role changes |
| A database constraint or trigger across the two schemas | It reads another module's tables, which ADR-0002 forbids, and part of the rule would live in SQL, away from the domain code and its messages |
