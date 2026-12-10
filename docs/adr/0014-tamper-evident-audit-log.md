# ADR-0014: Tamper-evident, hash-chained audit log

- **Status:** Accepted, amended by [ADR-0023](0023-audit-chain-canonical-form.md) (the canonical form that the hash covers)
- **Date:** 2026-12-06
- **Related:** [ADR-0002](0002-modular-monolith-dotnet.md), [ADR-0005](0005-multi-tenancy-shared-database-rls.md), [ADR-0010](0010-domain-events-outbox-wolverine.md)

## Context

"Evidence by default" is a core promise. Regulators and auditors (banks especially) need to
trust that the history of approvals, publications and acknowledgements hasn't been edited after
the fact. A plain log table can be silently modified by anyone with database access.

## Decision

**Module `Audit` owns an append-only, per-tenant hash-chained log. Other modules publish audit
facts as integration events through the outbox. The Audit module appends them.**

### Shape

`audit.entries`:

| Column | Notes |
| --- | --- |
| `id` | UUIDv7 |
| `tenant_id` | |
| `seq` | bigint, monotonic per tenant, unique `(tenant_id, seq)` |
| `occurred_at` | When the fact happened (from the event) |
| `recorded_at` | When it was appended |
| `actor_user_id`, `actor_display` | Who did it |
| `on_behalf_of_user_id` | For delegations |
| `action` | e.g. `documents.version.approved` |
| `subject_type`, `subject_id`, `subject_display` | What it happened to |
| `data` | jsonb: details, before/after for configuration changes |
| `ip`, `user_agent`, `correlation_id` | Request context |
| `prev_hash`, `hash` | The chain |

### Chaining

- `hash = SHA-256(prev_hash ‖ canonical_json(entry without hash))`. The genesis entry uses 32 zero bytes as `prev_hash`.
- Canonical JSON follows RFC 8785 (JCS) rules: sorted keys, no insignificant whitespace, UTC ISO-8601 timestamps.
  It's covered by golden-file tests so serialization changes can't silently break verification.
- **Appends serialize per tenant** with `pg_advisory_xact_lock(hashtextextended('audit:' || tenant_id, 0))`,
  then read the last `(seq, hash)` and insert the next one, all in one transaction.

### Why events rather than a direct write

- Modules don't touch other modules' tables ([ADR-0002](0002-modular-monolith-dotnet.md)).
- The outbox makes the audit fact **atomic with the business change** and guarantees delivery ([ADR-0010](0010-domain-events-outbox-wolverine.md)).
- `seq` reflects append order. `occurred_at` keeps the true time.

### Immutability

- The app role has `INSERT, SELECT` only on `audit.entries`. A trigger also rejects `UPDATE`/`DELETE`.
- Retention purges (Phase 5) run under the migrator role through a documented procedure.
  The procedure writes a *checkpoint* entry that anchors the chain after the purge.

### Verification

- `GET /api/v1/audit/verify` (permission `audit.verify`) and a CLI command recompute the chain and report the first broken link.
- Phase 5: daily **external anchoring**. Publish the latest `(seq, hash)` to the tenant admins by email and/or to object storage with object lock.
  This defends against a database superuser rewriting the whole chain.

### What is audited

Security events (sign-in and sign-out, role and assignment changes), configuration changes, the document lifecycle,
every workflow decision, acknowledgements, and exports (including audit exports).
Plain reads aren't audited in the MVP. "Viewed" tracking for sensitive document types is a later option.

## Consequences

### Positive

- Tampering by anyone who can't recompute the entire chain is detectable. With external anchoring, even full rewrites are.
- A concrete, demonstrable trust feature for regulated customers.

### Negative / costs

- Per-tenant append serialization limits audit throughput per tenant (fine: hundreds per second).
- A canonical serialization must be maintained forever (golden tests).

## Alternatives considered

| Option | Why not |
| --- | --- |
| Plain audit table | Silent edits are undetectable |
| EF change-tracking interceptor writing everything | Noisy, low-level (column diffs instead of business facts), crosses module boundaries |
| External ledger / blockchain | Operational complexity with no added trust over hash chain plus anchoring |
