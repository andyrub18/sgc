# ADR-0028: Each permission declares its reach, and Tenant Admin is built in

- **Status:** Accepted
- **Date:** 2026-12-12
- **Deciders:** Project owner
- **Related:** [ADR-0007](0007-authorization-scoped-rbac-positions.md) (amended: how a permission is held, the Tenant Admin template, last-admin protection),
  [ADR-0024](0024-endpoints-without-a-permission.md), [ADR-0023](0023-audit-chain-canonical-form.md),
  [Phase 0](../phases/00-foundations.md) tasks D4, D5, E2 and F4 and its Follow-ups ("Phase 1, Access module"), Phase 1 (spec to be written)

## Context

- **ADR-0007 checks a permission in two steps.** `RequirePermission(…)` on the endpoint accepts the permission "in *any* scope", and the handler then checks the resource,
  which "carries an org-unit path", against the scope of the role assignment (the Tenant, or an org unit).
- **Some resources belong to no org unit:** the tenant's branding, the audit log, and in Phase 1 the roles, the role assignments and the users.
  They have no path to check, so the first step is the only one. A role assigned on one branch that contains `tenancy.branding.manage` would then change the whole
  tenant's branding, and an Auditor of one division would read and verify the whole tenant's audit log.
  Phase 0 left three `PHASE-1` markers for this (`UpdateBranding`, `ListAuditEntries`, `VerifyChain`) and named the choice in its Follow-ups:
  these permissions count at Tenant scope only, or audit entries get a scope.
- **Some permissions belong to everyone.** `identity.me.manage` covers the caller's own account, and every signed-in user holds it "whatever their roles" (project owner, 2026-12-08).
  Task E2 gives the branding's read endpoint to "any authenticated user". Both are true today only because `TemporaryPermissionResolver` hardcodes them,
  and Phase 1 removes it. Held through a role, they could be edited away: a user locked out of their own account, or a shell that can't read the tenant's name.
- **ADR-0007 seeds Tenant Admin as an editable copy,** like the other templates ("They're copies, so tenants can edit them"), and protects
  "the last active Tenant Admin assignment". As a copy:
  - an administrator can remove from it the permissions needed to put them back, and nobody in the tenant can repair that;
  - once renamed, nothing says which role the protection is about;
  - it holds the permissions of the phase that created the tenant. Each later phase adds permissions to the catalog (documents, workflows, reading assignments).
- **The other templates grow too.** A tenant created in Phase 1 has an Author role without Phase 2's document permissions.
- **Role assignments go to users, positions or groups** (ADR-0007). The Organization module ends assignments and empties positions on its own,
  and time alone ends a dated assignment. The Access module can't refuse either.
- **The catalog holds names only** (`PermissionCatalog`, task D5). Each module registers its permissions with `AddPermissions(…)`.
  `GET /bff/user` lists the ones the user holds in any scope, so that the SPA hides what they can't do.

## Decision

**Each permission declares its reach in the catalog: an org unit, the tenant, or every user. The Access module holds a permission accordingly.
Tenant Admin is a built-in role that holds the whole catalog.**

### Reach

| Reach | Its resources | A user holds it when | Examples |
| --- | --- | --- | --- |
| `OrgUnit` | Carry an org-unit path | A role assignment gives it in any scope. The handler then checks the resource (ADR-0007, unchanged) | `organization.positions.manage`, later `documents.publish` |
| `Tenant` | Belong to no org unit | A role assignment gives it **at Tenant scope** | `tenancy.branding.manage`, `audit.read`, `audit.verify`, managing roles, role assignments and users |
| `EveryUser` | Are the caller's own, or what every user of the tenant sees | They are signed in and active. No role is involved | `identity.me.manage`, `tenancy.branding.read` |

- **A module names the reach when it registers a permission.** There's no default: a registration without a reach doesn't compile.
- **Endpoints don't change.** `RequirePermission(P)` reads P's reach from the catalog. For a `Tenant` permission it's the whole check, so the three `PHASE-1` markers go.
- **A role may mix `OrgUnit` and `Tenant` permissions,** as ADR-0007's Auditor does (read-only across a scope, plus `audit.read`).
  Assigned on an org unit, its `Tenant` permissions give nothing. The assignment is accepted, and the UI says so: the role editor marks those permissions,
  and assigning such a role on an org unit shows what it won't give there.
- **`EveryUser` permissions are in no role.** The role editor doesn't offer them and the API refuses them, so no edit takes them away. A deactivated user holds none.
- **`GET /bff/user` follows the same rules:** an `OrgUnit` permission is listed when held in any scope, a `Tenant` permission when held at Tenant scope, an `EveryUser` permission always.

### Tenant Admin

- **One per tenant, created with the tenant, and known by a fixed key,** not by its name. Its name can change. It can't be deleted.
- **It holds every permission of the catalog, by definition.** Nothing is stored, so a later phase's permissions are its own from the first start. Its permissions can't be edited.
- **It's assigned at Tenant scope only.** An administrator of one division is a role the tenant defines.
- **Last-admin protection:** a tenant always keeps at least one Tenant Admin assignment made **directly to an active user, without an end date**.
  - The Access module refuses to revoke that assignment or to give it an end date.
  - The Identity module refuses to deactivate that user. It asks the Access module first, through its Contracts.
  - Tenant Admin may also be assigned to positions and groups. Those assignments don't count for this rule: a position can become empty without the Access module's say.

### The other templates

- Quality Manager, Author, Approver, Reader and Auditor stay editable copies (ADR-0007). Each keeps the key of the template it came from. A role the tenant creates, or copies, has none.
- The step that gives a tenant its default roles can run again: it adds a template's new permissions to the roles that still carry its key.
  Development runs it at each start. No tenant is in production before the pilot.
- What an upgrade does to the roles of a tenant in production is decided before the pilot (see Follow-ups). The key keeps both answers possible.

## Consequences

### Positive

- A tenant-wide endpoint is right with `RequirePermission` alone. Nothing per endpoint can be forgotten, and the reach is written once, next to the permission.
- No role edit can lock a user out of their own account, or a tenant out of its own administration.
- A new phase's permissions reach Tenant Admin without a migration.
- The SPA's summary is true for tenant-wide features: a page appears only for a user who can use it.
- The role editor can show what each permission covers, from the catalog.

### Negative / costs

- **A role assigned on an org unit gives less than its list shows.** The UI must say it everywhere a role assignment is made or read, and so must the "Why can Jean see this?" explainer.
- **Tenant Admin can't be trimmed.** At least one person always holds everything, the audit log included. What limits them is the log itself:
  every action of theirs is recorded, and the application can't change or delete an entry (ADR-0014).
- **One assignment goes against "positions, not people".** The person who holds the direct assignment must hand it over before leaving:
  the successor is assigned first, then the leaver can be deactivated. The refusal's message says so.
- **If that person can no longer sign in, nobody in the tenant can name another.** Recovery is an operator's action, outside the web app (see Follow-ups).
- **Reach is fixed in code.** A tenant can't scope `audit.read` to a division. Audit entries per org unit would need a new ADR.
- **Every permission registration changes once,** in the Tenancy, Identity and Audit modules, to name its reach.

### Follow-ups

- [x] On acceptance: ADR-0007's status line says "amended by ADR-0024 and ADR-0028".
- [ ] Phase 1 spec: the reach and the localized labels in the catalog, the three `PHASE-1` markers removed, and `.claude/rules/backend.md` (registering a permission).
- [ ] Vision glossary: *Permission* gains its reach. *Reach* is a new term, distinct from a role assignment's *scope*.
- [ ] Before the pilot: how an upgrade adds a release's new permissions to the template roles of a tenant in production, and how the audit log records it
  (added automatically, or offered to an administrator).
- [ ] Phase 5: the operator's recovery when no Tenant Admin can sign in, with "creating the one tenant outside Development" (Phase 0 Follow-ups).

## Alternatives considered

| Option | Why not |
| --- | --- |
| Check the Tenant scope in each handler, as the `PHASE-1` markers suggest | Each tenant-wide endpoint must remember it, and a forgotten check lets any scope through. `GET /bff/user` would still list the permission for a user who holds it on one unit, so the SPA would show a page that answers 403 |
| Give audit entries and settings an org unit, so that every permission stays scoped | A sign-in or a branding change has no unit. The unit would have to enter every audit fact and the hashed form of an entry (ADR-0023) |
| Refuse to assign on an org unit a role that holds a `Tenant` permission | ADR-0007's own Auditor mixes both. Tenants would need two roles for each such job, and two assignments per person |
| Tenant Admin as an editable copy (ADR-0007 as written) | An edit can remove the permissions needed to undo it. Renamed, nothing identifies it. It misses each later phase's permissions until someone adds them |
| A hidden role, assigned to every user, for what everyone holds | One assignment per user to keep in step with the users, or a virtual role that is the reach under another name. Either way a role that tenants would expect to edit |
| Count everyone who holds Tenant Admin, through positions and groups too, for the last-admin rule | The Access module can't refuse what the Organization module does (an assignment ended, a position emptied), and nothing can refuse a date passing. The rule would hold only if every such change asked the Access module first |
