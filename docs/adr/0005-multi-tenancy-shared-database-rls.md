# ADR-0005: Multi-tenancy: shared database, tenant column, row-level security

- **Status:** Accepted, amended by [ADR-0019](0019-message-handlers-public-adapters-runtime-codegen.md) (Wolverine's tables in the `wolverine` schema are global)
  and [ADR-0020](0020-data-protection-keys-global-table.md) (`identity.data_protection_keys` is global)
- **Date:** 2026-12-06
- **Related:** [ADR-0004](0004-postgresql-single-datastore.md), [ADR-0006](0006-authentication-keycloak-oidc-bff.md), [ADR-0010](0010-domain-events-outbox-wolverine.md)

## Context

SGC ships as multi-tenant SaaS and as single-tenant on-premise, from one codebase. The prototype
declared multi-tenancy "absolutely necessary" but its `document` table had no tenant column,
so every logged-in user could read every document. Tenant isolation is the most serious
security property of the product. One missed `WHERE` clause can't be allowed to break it.

## Decision

**Shared database, shared schema, a `tenant_id` column on every tenant-owned table, with two
independent layers of enforcement: EF Core global query filters AND PostgreSQL row-level security (RLS).**
On-premise is the same code with exactly one tenant.

### Tenant resolution

- A scoped `ITenantContext` exposes the current `TenantId`. It's set **once per request** by middleware, and once per message by the messaging pipeline.
- **SaaS:** resolved from the host name (`{slug}.<saas-domain>` or a verified custom domain), then **checked against the authenticated user's tenant**. A mismatch returns 403.
- **On-prem:** resolved from configuration (`Tenancy:Mode = Single`).
- **The tenant id is never read from the request body, query string or a client-controlled header.**

### Layer 1: application (EF Core)

- Tenant-owned entities implement `ITenantOwned { TenantId TenantId }`.
- A model convention adds `HasQueryFilter(e => e.TenantId == tenantContext.TenantId)` to every `ITenantOwned` entity.
- A `SaveChanges` interceptor stamps `TenantId` on insert and throws if a tracked entity's tenant differs from the context.
- `IgnoreQueryFilters()` is **banned** outside code explicitly marked for system use (enforced by an architecture test).

### Layer 2: database (RLS)

```sql
ALTER TABLE documents.documents ENABLE ROW LEVEL SECURITY;
ALTER TABLE documents.documents FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON documents.documents
  USING      (tenant_id = current_setting('app.tenant_id', true)::uuid)
  WITH CHECK (tenant_id = current_setting('app.tenant_id', true)::uuid);
```

- The application connects as the **app role**, which owns no tables. Migrations run as the **migrator role**.
- A `DbConnectionInterceptor` runs `SELECT set_config('app.tenant_id', @tenantId, false)` every time a connection is opened from the pool.
- If the setting is missing, the policy matches nothing: **fail closed**.
- Every migration that creates a tenant-owned table must add the policy. A helper (`migrationBuilder.EnableTenantRls("schema.table")`) and an architecture/integration test that queries `pg_policies` enforce this.

### Everything else carries the tenant

- **Messages:** the tenant id is on the message envelope. Handlers restore `ITenantContext` before running.
- **Caches:** keys are prefixed `t:{tenantId}:`.
- **File storage:** keys are prefixed `{tenantId}/`.
- **Logs and traces:** `tenant.id` is attached as a structured property.
- **Global tables** (not tenant-owned): `tenancy.tenants`, `tenancy.domains`, the permission catalog. They're few, read-mostly and explicitly listed.
- **Cross-tenant background work** (e.g. the nightly review-due scan) enumerates tenants from `tenancy.tenants` and runs each tenant's work inside its own tenant scope.

### Future: dedicated database per tenant

For large customers, `ITenantContext` can resolve a per-tenant connection string. RLS stays on regardless.
This ADR doesn't implement it. It only avoids blocking it.

## Consequences

### Positive

- Two independent layers: a forgotten filter in code is still blocked by Postgres, and vice versa.
- One schema to migrate. Cheap tenants. On-prem gets the same code path.

### Negative / costs

- Every tenant table needs the policy, and the tests must catch omissions.
- Raw SQL must run on connections that went through the interceptor (i.e. through the module's `DbContext`).
- Noisy-neighbor risk in SaaS; per-tenant DBs remain the escape hatch.

### Required tests

- Isolation suite: data written as tenant A is invisible as tenant B, through EF *and* through raw SQL.
- Schema test: every table with a `tenant_id` column has RLS enabled, forced, and a `tenant_isolation` policy.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Database per tenant only | Heavy for small tenants (migrations × N, connection pools × N) |
| Schema per tenant | Migration fan-out and catalog bloat; no stronger than RLS in practice |
| Application filters only | One missed filter is a data breach; no defense in depth |
| Finbuckle.MultiTenant | Good library, but our RLS integration is custom anyway; a thin in-house layer is ~200 lines. Revisit if we add per-tenant databases |
