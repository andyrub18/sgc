# ADR-0020: Data Protection keys are a global table

- **Status:** Accepted
- **Date:** 2026-12-08
- **Deciders:** Project owner
- **Related:** [ADR-0004](0004-postgresql-single-datastore.md), [ADR-0005](0005-multi-tenancy-shared-database-rls.md) (amended: global tables),
  [ADR-0006](0006-authentication-keycloak-oidc-bff.md), [ADR-0013](0013-ports-and-adapters-for-deployment-parity.md), [Phase 0](../phases/00-foundations.md) task C8

## Context

- **ADR-0006:** the session lives in a cookie that ASP.NET Core Data Protection encrypts. Its keys "are persisted in Postgres so sessions survive restarts
  and work across instances". ADR-0004 keeps them in Postgres too.
- **ADR-0005:** every table is tenant-owned, with `tenant_id`, a query filter and row-level security, except a few global tables that are "explicitly listed":
  `tenancy.tenants`, `tenancy.domains` and the permission catalog. ADR-0019 added Wolverine's tables to that list.
- **Data Protection has one key ring per application.** A single key manager reads all the keys and picks the default one. It reads them outside any request,
  and so without a tenant. A tenant-owned table would hide every key from it.
- **Task C8** stores the keys in the Identity module's schema, through Microsoft's `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` package.

## Decision

**`identity.data_protection_keys` is a global table, added to ADR-0005's list.**

- It has no `tenant_id`, no query filter and no row-level security. The Identity module declares its entity with `IsGlobal()`.
- `sgc_app` may read keys and add new ones, which is all Data Protection does. Its migration takes `UPDATE` and `DELETE` away, so an existing key can't be
  changed or erased by the Host.
- The application name of Data Protection is `sgc`, in every environment, and it never changes: changing it makes every session cookie unreadable.
  Environments are kept apart by having separate key tables, not by the name.
- Data Protection is configured in one place, the Identity module (`AddIdentityModule`).

## Consequences

### Positive

- Sessions survive restarts and work across instances of the Host, on-premise as in SaaS, with nothing but Postgres (ADR-0013).
- One key ring, rotated by Data Protection itself every 90 days, with no per-tenant key management.

### Negative / costs

- **A session cookie isn't bound to a tenant by its encryption.** A cookie decrypts on any tenant's host. In `Single` mode there is one tenant.
  In `Host` mode (Phase 5), the check of the user's `sgc:tenant_id` claim against the resolved tenant is what binds a cookie to a tenant (Phase 0 Follow-ups).
- **The keys are only as safe as the table.** Without an XML encryptor they are stored in clear: reading the table, or a backup, is enough to forge any cookie.
  Adding rows is enough to plant a key, revoke every key (everyone is signed out), or store a row that stops the key ring from loading.
  Revoking `UPDATE` and `DELETE` only keeps existing keys from being changed or erased.
- **A database copy carries the keys.** Restoring a production database into another environment without deleting its keys lets that copy issue cookies
  that production accepts.
- **Several instances starting on an empty table can each create a key,** and for up to a day each may reject the others' cookies. On a new database, start one instance first.

### Follow-ups

- Before the deploy work, decide how keys are protected at rest: access control and encrypted backups, or an encryption certificate that each deployment,
  on-premise included, provides and rotates (`ProtectKeysWithCertificate`). Another option: the Host only reads keys and something else creates them.
- The I1 allow-list of global entity types includes `DataProtectionKey`.

## Alternatives considered

| Option | Why not |
| --- | --- |
| A tenant-owned key table | Data Protection reads its key ring without a tenant, so row-level security would hide every key. |
| One key ring per tenant (a Data Protection instance or a purpose per tenant) | The cookie handler uses one protector for the application. Keying it by tenant means replacing its ticket format and managing a key ring per tenant, for no gain in `Single` mode; the Phase 5 claim check already binds a session to a tenant. |
| Keys in the file system or a shared volume | Instances would need a shared volume, which on-premise installs and scaled deployments don't have by default. ADR-0004 and ADR-0006 put the keys in Postgres. |
