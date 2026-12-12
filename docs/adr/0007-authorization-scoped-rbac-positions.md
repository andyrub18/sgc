# ADR-0007: Authorization: in-app scoped RBAC anchored on positions

- **Status:** Accepted, amended by [ADR-0024](0024-endpoints-without-a-permission.md)
  and [ADR-0028](0028-permission-reach-and-built-in-tenant-admin.md) (how a permission is held, the Tenant Admin role, last-admin protection)
- **Date:** 2026-12-06
- **Related:** [ADR-0006](0006-authentication-keycloak-oidc-bff.md), [ADR-0009](0009-approval-workflow-engine.md), [vision §7](../vision.md#7-domain-glossary)

## Context

Enterprises need **hierarchical, configurable** access: "Quality Managers can publish anything
in Operations and its sub-departments", "Branch managers can edit their branch's procedures",
"Auditors can read everything". Role assignments must survive staff turnover. That is the
product's knowledge-retention promise. The prototype had a free-text `role` column and a
hardcoded `"Admin" | "Éditeur" | "Lecteur"` type.

## Decision

**Authorization is implemented in SGC (module `Access`) as role-based access control with
org-unit scopes. Principals can be users, *positions* or groups.**

### Model

| Concept | Shape |
| --- | --- |
| **Permission** | Constant defined in code, in each module's Contracts (`documents.publish`, `workflows.definitions.manage`…). Registered in a catalog with localized labels. **Tenants can't invent permissions.** |
| **Role** | Tenant-defined bundle: `Role(id, tenant_id, name, description, permissions[])`. Seeded templates: *Tenant Admin, Quality Manager, Author, Approver, Reader, Auditor*. They're copies, so tenants can edit them. |
| **Role assignment** | `(principal_type: User\|Position\|Group, principal_id, role_id, scope, include_descendants, valid_from, valid_to)` where `scope` is *Tenant* or an *Org unit*. |
| **Resource grant** *(Phase 2)* | Exception-based sharing on a folder or document: `(resource, principal, level: View\|Edit\|Manage)`. |

### Evaluation

A user has permission **P** on resource **R** (which carries an org-unit path) if:

- there's an active role assignment whose **principal** is the user, or one of the user's *current* positions
  (primary or acting assignments), or a group containing the user or one of those positions;
- AND whose role contains **P**;
- AND whose scope covers R: scope = Tenant, OR R's unit = scope unit, OR (`include_descendants` AND `R.unit_path <@ scope.unit_path`);
- OR a resource grant applies.

Implementation:

- ASP.NET Core policy-based authorization.
  - **Endpoint level:** `.RequirePermission(Permissions.Documents.Read)` checks the permission in *any* scope (coarse gate).
  - **Resource level:** handlers call `IAuthorizationService.AuthorizeAsync(user, resource, permission)` with a scope-aware handler.
- **List queries filter in SQL.** For the request, compute the user's *visible scope paths* for the permission, then apply
  `unit_path <@ ANY(@paths)` plus grants in the query. **Never filter in memory after paging.**
- **Caching:** the effective assignments per user live in HybridCache under `t:{tenant}:authz:{user}:{version}`.
  Any change in Organization or Access bumps a per-tenant *authz version*, which invalidates the cache.
- **Last-admin protection:** the last active Tenant Admin assignment can't be removed.

### Deliberate choices

- **Positions as principals:** when someone takes over a position, they inherit its roles automatically. Acting assignments cover interim periods.
- **Delegation does not transfer permissions.** A delegation reroutes *approval tasks* ([ADR-0009](0009-approval-workflow-engine.md)) for a date range. It doesn't grant the delegator's roles. This prevents privilege laundering.
- **Separation of duties** (author ≠ approver) is a workflow rule, not an access rule.
- **Auditor** is a read-only role across a scope, plus `audit.read`.

### Guardrails

- An integration test lists every endpoint in `EndpointDataSource` and **fails if any lacks authorization metadata**, except a small explicit allow-list (`/health*`, `/bff/login`, OIDC callbacks).
- Authorization decisions that deny on a resource are logged (not audited) with the reason, for support.

## Consequences

### Positive

- Matches real org charts. Assignments survive turnover. One model covers coarse and fine-grained access.
- Works identically on-prem (no external policy service).

### Negative / costs

- More complex than flat RBAC. Needs a clear admin UI ("Why can Jean see this?" explainer, Phase 1 stretch).
- Permission checks touch Organization data, so caching and invalidation must be right. Tests cover them.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keycloak roles/groups | No org-unit scoping; puts business data in the IdP; changes need IdP admin |
| OpenFGA / SpiceDB (ReBAC) | Powerful, but another service and data-sync burden for on-prem. Revisit if resource-level sharing dominates |
| Casbin | Adds a policy DSL; our model is simple enough to express in SQL plus C# |
| Flat global roles (prototype) | No hierarchy; can't express "within my department" |
