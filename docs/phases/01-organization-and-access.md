# Phase 1: Organization and access

- **Status:** Ready (approved by the project owner, 2026-12-12)
- **Branches:** one per task from `main` (`feat/p1-b2-org-units`), each merged through a pull request ([ADR-0018](../adr/0018-task-branches-merged-continuously.md)).
- **Implements:** ADR-0007, 0027 and 0028 in full. ADR-0006 as ADR-0027 amends it (who may sign in). ADR-0013 for the identity provider's admin port.
  It applies ADR-0002, 0004 (`ltree`), 0005, 0010, 0014, 0022 and 0024 to two new modules.

## 1. Goal

The **org chart and scoped roles become real**. A tenant loads its org units, positions and people, gives roles to positions within a scope,
and invites its users. Phase 0's temporary resolver goes: every permission comes from a role assignment in SGC, and only an invited user can sign in.

After this phase, a later module can ask two questions and trust the answers: *who holds this position?* and *may this user do this on this org unit?*

### Rules the project owner decided (2026-12-12)

- **A position can have several holders at once.** The glossary's "seat" doesn't mean one person.
- **A user has at most one primary assignment at a time**, and any number of acting ones.
- **The org chart is imported as three CSV files keyed by code:** units, positions, people. SGC doesn't infer positions from a flat HR list.
- **Keycloak sends the invitation** ([ADR-0027](../adr/0027-keycloak-sends-the-invitation.md)). SGC sends no email of its own in this phase.
  For SaaS, an invitation in each tenant's own branding is a requirement: a later ADR meets it, before Phase 5.
- **Each permission declares its reach, and Tenant Admin is built in** ([ADR-0028](../adr/0028-permission-reach-and-built-in-tenant-admin.md)).

### Rules confirmed with this spec (2026-12-12)

The project owner approved these with the spec. The last column keeps the choice that wasn't taken.

| Rule | Tasks | The choice not taken |
| --- | --- | --- |
| Every signed-in user can read the org chart, and find a colleague by name or email (two EveryUser permissions) | B5, D6 | An OrgUnit permission: a tenant could hide units from each other, but every user would need a role to see anything, and later pickers (approvers, readers) need a broad read |
| An org unit's type is a short label the tenant writes, with the ones it already uses suggested. Nothing depends on it yet | B2, B7 | A fixed list in code (company, division, department, branch, team), translated |
| Importing the people file sends the invitations at once. Units and positions can be imported earlier, alone | B8, D7, E7 | A "created, not invited yet" status, which ADR-0027 doesn't have: a new ADR (`/adr`) |
| Deactivating a user leaves their assignments. The tree shows the holder as deactivated, and the confirmation lists their positions | D5, E8 | End them at deactivation: reactivating wouldn't bring them back |
| In Phase 1 only Tenant Admin and Auditor hold permissions. The four other templates are created empty | C3 | Give one of them the org chart's management |
| An import raises the same audit facts as the same changes by hand, and one summary fact | B7, B8 | The summary alone, with the files' hashes: a shorter log, but no entry for each unit, position or assignment |
| A permission's label and description are web messages (`CLAUDE.md` rule 6). The catalog serves names and reach | C1, E9 | Backend resources, served by the API: ADR-0007 says "a catalog with localized labels" and doesn't say where |
| Groups wait for Phase 3, where the approver rules first use them | §2 | Build them now, before anything uses them |

### Exit demo (script)

The demo files are in `deploy/demo/bank/` (task B8): a fictional bank with 12 org units, 30 positions and 6 people.

1. `dotnet run --project backend/src/Sgc.AppHost`, then sign in as `admin@demo.test`. The sidebar shows **Organization**, **Users**, **Roles** and **Audit**.
   `GET /bff/user` lists every permission of the catalog. The realm has no `sgc-admin` role: the account is Tenant Admin through a role assignment in SGC.
2. Organization → Import: choose `units.csv` and `positions-invalid.csv`. The dry run reports one error, with its file, line and column
   (a position in an unknown unit). The organization page is still empty.
3. Choose `units.csv` and `positions.csv`. The dry run reports 12 units and 30 positions to create, and no error. Confirm.
   The tree shows the units. Each unit lists its positions, all marked *vacant*.
4. Roles → New: create "Responsable d'agence" with the two permissions that manage an org unit's structure and its assignments.
   Assign it to the **position** "Directrice d'agence, Pétion-Ville", on the unit "Agence de Pétion-Ville" and its sub-units.
5. Users → Invite: Marie Joseph, `marie.joseph@demo.test`, in Haitian Creole, holding that position. Mailpit receives the invitation, in Creole.
   Its link opens Keycloak, which verifies the address and takes a password, then links back to SGC. Marie signs in and lands on the dashboard, in Creole.
6. As Marie: the organization page shows the whole bank. In Pétion-Ville she adds the position "Caissier". In "Agence du Cap-Haïtien" she has no edit action,
   and the API answers 403 to the same request sent by hand. The sidebar shows neither Users nor Roles.
7. Turnover. As the administrator: invite Jean Pierre, end Marie's assignment now, and assign Jean to the position. No role is touched.
   Jean can add a position in Pétion-Ville. Marie's next save there gets 403.
8. Organization → Import: choose `people.csv`. The dry run reports 6 people to invite and 6 assignments. Confirm.
   Mailpit receives 6 invitations, and the tree shows the holders.
9. Users → Marie → Deactivate. In Marie's open tab, the next action leads to Keycloak's sign-in page (ADR-0006), a reload to the landing page,
   and signing in again is refused with a message.
   `outsider@demo.test`, an account that exists in Keycloak and was never invited, is refused too, with its own message.
10. As the administrator, revoke your own Tenant Admin assignment, then deactivate yourself. Both are refused, with a message that says why.
11. Audit log: the import, the role, the role assignment, the invitations, the assignments and the deactivation are listed with readable labels. **Verify chain** reports ✅.
    Switch to Haitian Creole, then English: every new screen changes.
12. CI on the pull request is green. Steps 1 to 11 are the Playwright exit demo (task F2).

## 2. Scope

### In

- The **Organization** module: org units, positions, reporting lines, unit heads, assignments, and the import from CSV files.
- The **Access** module: the permission catalog's reach, roles, the built-in Tenant Admin, the template roles, role assignments on users and positions,
  evaluation with a cache, resource checks, and scope filters in SQL.
- **Identity:** invitations through Keycloak, sign-in for invited users only, deactivation that ends sessions, the users list.
- **Web:** the organization, import, users and roles pages, in French, Haitian Creole and English.
- The Phase 0 follow-ups listed below, and the quality gates in §5.

### Out (later phases)

- Resource grants on folders and documents, and the documents' permissions in the template roles (**Phase 2**).
- **Groups** as principals (**Phase 3**, with the approver rules, their first use).
  `principal_type` leaves room for them ([ADR-0007](../adr/0007-authorization-scoped-rbac-positions.md)).
- Delegation, and the approver rules that read reporting lines and unit heads (**Phase 3**, [ADR-0009](../adr/0009-approval-workflow-engine.md)). Phase 1 only stores them.
- Emails sent by SGC: `IEmailSender`, its SMTP adapter and the Notifications module (**Phase 3**, ADR-0027).
- The tenant setup wizard and template packs, and an Excel import if a pilot asks for one (**Phase 4**).
- Creating a tenant and its first administrator outside Development (ADR-0027), and adding new permissions to a production tenant's template roles (ADR-0028):
  **Phase 4**, before the pilot. Phase 0's follow-up placed the first in Phase 5, and the pilot needs it earlier.
  Phase 4's spec also decides whether the pilot gets a Keycloak theme early (ADR-0027).
- SAML, LDAP and SCIM (`ee/`), the Keycloak theme, tenant settings beyond branding (session lifetimes, enabled languages),
  the SaaS realm ADR, and the operator's recovery when no Tenant Admin can sign in (**Phase 5**).
- The org chart drawn as a diagram (**after the MVP**, with the process maps of [vision §10](../vision.md#10-scope), when the diagram canvas arrives).

### Phase 0 follow-ups taken by this phase

| Phase 0 follow-up | Task |
| --- | --- |
| Invitations: who may sign in | D3, D4 |
| Deactivating a user: end their sessions | D5 |
| Access module: permissions every user holds | A1, C5 |
| Access module: tenant-wide settings need the permission at Tenant scope | A1, C5, C7 |
| Access module: the roles come from SGC | C5, C7 |
| Access module: the permissions summary in one pass, and the catalog's labels | C5, E9 |
| CI's pinned actions | F3 |
| A seeder's tenant | A2 |
| File uploads in an API group (was Phase 2: the import is the first upload) | B7 |
| The `-chiseled-extra` image, for the time zones' data (the import reads days in the browser's zone) | B8 |
| The shared messages chunk | E1 |
| A title per page | E2 |
| The product tour's focus | E2 |

The other follow-ups keep their place in [Phase 0's list](00-foundations.md#8-follow-ups). Each names the phase or the event that takes it.

## 3. Target layout at the end of Phase 1

```text
backend/src/Modules/Organization/{Sgc.Modules.Organization, Sgc.Modules.Organization.Contracts}   # schema organization
backend/src/Modules/Access/{Sgc.Modules.Access, Sgc.Modules.Access.Contracts}                     # schema access
backend/src/Shared/Sgc.Shared.Infrastructure/Csv/                                                 # the CSV reader of both imports
backend/tests/{Sgc.Modules.Organization.Tests, Sgc.Modules.Access.Tests}
web/src/features/{organization, users, access}/
web/src/routes/_main/                 # /organization, /organization/import, /users, /users/$id, /roles, /roles/$id
web/e2e/phase-1.spec.ts
deploy/demo/bank/{units, positions, positions-invalid, people}.csv
deploy/keycloak/sgc-dev-realm.json    # + client sgc-admin-api, fixed user ids, outsider@demo.test, texts in fr, ht and en
.github/dependabot.yml
```

### What each module may ask

A module references only other modules' Contracts ([ADR-0002](../adr/0002-modular-monolith-dotnet.md)). The new references:

| Module | Asks | For |
| --- | --- | --- |
| Organization | Identity | Users by id and by email: holders' names, the people file |
| Access | Organization | A user's assignments, the paths of scope units, Organization's authz version |
| Access | Identity | Whether a principal exists and is active |
| Access | Tenancy | The tenant's default language, which names its default roles (C3) |
| Identity | Access | Whether a user holds the last Tenant Admin assignment that counts (ADR-0028) |
| Identity | Organization | The positions shown in the users list |
| Audit | Organization, Access | Their audit facts, as in Phase 0 |

### Permissions

| Permission | Reach | It allows |
| --- | --- | --- |
| `organization.read` | EveryUser | Reading org units, positions and their holders |
| `organization.structure.manage` | OrgUnit | Creating, changing, moving and archiving org units and positions |
| `organization.assignments.manage` | OrgUnit | Starting and ending assignments on a unit's positions |
| `organization.import` | Tenant | Importing the org chart from CSV files |
| `identity.users.lookup` | EveryUser | Finding a user by name or email, for pickers |
| `identity.users.read` | Tenant | Listing users with their status |
| `identity.users.manage` | Tenant | Inviting, sending an invitation again, deactivating, reactivating |
| `access.roles.read` | Tenant | Reading roles, the catalog and role assignments |
| `access.roles.manage` | Tenant | Creating, changing and deleting roles |
| `access.assignments.manage` | Tenant | Giving and revoking role assignments |

Phase 0's five keep their names: `tenancy.branding.read` and `identity.me.manage` are EveryUser,
`tenancy.branding.manage`, `audit.read` and `audit.verify` are Tenant (ADR-0028).

### Audited actions

| Module | Actions |
| --- | --- |
| Organization | `organization.unit.created`, `.changed`, `.moved`, `.archived`, `.head_changed` · `organization.position.created`, `.changed`, `.archived` · `organization.assignment.started`, `.ended` · `organization.chart.imported` |
| Access | `access.role.created`, `.changed`, `.deleted` · `access.role_assignment.granted`, `.changed`, `.revoked` |
| Identity | `identity.user.invited`, `.invitation_resent`, `.deactivated`, `.reactivated` (a first sign-in stays `identity.user.signed_in` with `firstSignIn`) |

## 4. Workstreams and tasks

These hold for every task, and a task only lists what it adds:

- **Tests.** An endpoint has "the standard four": the happy path, 403 without the permission, 404 for another tenant's id, and 400 for an invalid request.
  An endpoint with an EveryUser permission has 401 without a session in place of the 403. Anything that touches persistence, tenancy,
  authorization or messaging is an integration test on Postgres.
- **Audit.** A write raises its audit fact in the same transaction ([ADR-0022](../adr/0022-audit-facts-are-integration-events.md))
  and adds its line to `AuditFactHandler`. §3 lists the actions.
- **Tenancy.** A new table has `tenant_id`, the query filter and `EnableTenantRls` ([ADR-0005](../adr/0005-multi-tenancy-shared-database-rls.md)).
- **Strings.** A task with UI adds its strings to `web/messages/fr.json`, `ht.json` and `en.json`, error codes included.
  The pull request lists the drafted Haitian Creole under "Creole review needed".
- **API client.** A task that changes an endpoint commits the API document and `web/src/api/schema.d.ts`.
- **Realm.** A task that changes `deploy/keycloak/sgc-dev-realm.json` updates `deploy/keycloak/README.md` and `DevRealmTests` with it.

Order of work: A, B, D1, C, D2 to D7, then D9 and D8 (D9 first: owner's decision, 2026-12-26). E1 and E2 can start at once, and each page follows its endpoints. F2 comes last.
Until C7, the Phase 0 resolver still answers, so B's endpoints work under it.

### A. Groundwork

- [x] **A1 The catalog knows each permission's reach** ([ADR-0028](../adr/0028-permission-reach-and-built-in-tenant-admin.md)).
  `AddPermissions` takes each permission with its reach (`OrgUnit`, `Tenant`, `EveryUser`). No overload goes without one.
  The catalog serves a permission's reach and module. Phase 0's five permissions get the reaches in §3.
  - **Done when:** a registration without a reach doesn't compile. Nothing changes yet for a signed-in user: the Phase 0 resolver ignores the reach until C7.
    (C1 changed that: the Phase 0 resolver now gives every user the EveryUser permissions.)
  - **Tests:** the catalog returns each reach; registering a name twice still throws.
- [x] **A2 A development seeder can seed a tenant's data** (Phase 0 follow-up).
  A seeder names the tenant it seeds and runs inside it, through the internal `TenantContext.Set` that the message middleware uses. It can then save tenant-owned rows
  and raise integration events. Seeders run in a stated order: Tenancy, Identity, Access.
  - **Done when:** a test seeder saves a tenant-owned row and its audit fact, and row-level security still hides the row from another tenant.
  - **Tests:** the above; a seeder that names no tenant still can't save a tenant-owned row.

  *Done: the migration service runs no messaging, so a seeder of a tenant's data (`IDevelopmentTenantSeeder`) runs in the Host,
  while it starts in Development, as `sgc_app`, inside the tenant `Tenancy:DefaultTenantSlug` names (project owner, 2026-12-12).
  The demo tenant itself stays the migration service's. `.claude/rules/backend.md` (Migrations, Development data) has the rules.*
- [x] **A3 The vision's glossary carries this phase's terms.** *Position:* several holders at once. *Assignment:* one primary per user at a time.
  *Permission:* declares its reach. *Reach:* new term (ADR-0028). *Role assignment:* its scope is the tenant or an org unit. "Last reviewed" is updated.
  - **Done when:** the pull request calls out the glossary changes, since they become names in code (`.claude/rules/docs.md`).

### B. Organization module ([ADR-0002](../adr/0002-modular-monolith-dotnet.md), [ADR-0004](../adr/0004-postgresql-single-datastore.md))

- [x] **B1 Scaffold the module** with `/new-module`: both projects, the `organization` schema, its test project, the Host and the migration service,
  the route group `/api/v1/organization`, and its four permissions with their reach.
  - **Done when:** the build passes, the first migration applies as `sgc_migrator`, and the architecture tests cover the module.
- [x] **B2 Org units.** An `OrgUnit` has a parent, a `path` (`ltree`), a type, a code, a name and a status (`Active`, `Archived`).
  Endpoints under `/units` create, change, move and archive one, with `organization.structure.manage`.
  - Path labels come from the units' ids, so a new name or code never rewrites a path. A move rewrites the paths of the whole subtree in one statement.
  - A code is 1 to 32 letters, digits, `-` or `_`, unique among the tenant's active units whatever the case. The type is a short label (§1).
  - A tenant may have several top-level units. A move under the unit itself or one of its descendants is refused (409).
  - Archiving is refused while the unit has an active sub-unit or position (409). Nothing is deleted: later phases point to units.
    B2 checks the sub-units; B3 added positions to the check.
  - **Done when:** the four endpoints work and each raises its fact, with before and after for a change and a move.
  - **Tests:** the standard four; a duplicate code, a cycle and an archive with children get 409; after a move, `path <@` finds the descendants under the new parent.
- [x] **B3 Positions.** A `Position` has a unit, a title, a code (unique among active positions), an optional position it reports to, and a status.
  A unit has at most one head position, one of its own ([ADR-0009](../adr/0009-approval-workflow-engine.md)'s `UnitHead`).
  Endpoints under `/positions` create, change (title, code, unit, reports-to) and archive one. `PUT /units/{id}/head` sets or clears the head.
  - A position may report to a position of another unit. A reporting cycle is refused (409).
  - Archiving is refused while the position has a holder, now or later, or while another position reports to it (409). Archiving a head clears the unit's head.
    B3 checks the reports; B4 adds the holders to the check.
  - Moving a head position to another unit clears its old unit's head too (owner's decision, 2026-12-14).
  - Setting or clearing a head, by `PUT /units/{id}/head`, by archiving the head or by moving it away, raises `organization.unit.head_changed`
    with the head before and after (owner's decision, 2026-12-14).
  - Nothing reads reporting lines or heads before Phase 3. Phase 1 stores and shows them.
  - **Done when:** the endpoints work and each raises its fact.
  - **Tests:** the standard four; a cycle, an archive with an active report and a head from another unit are refused (B4 tests the archive with a holder).
- [x] **B4 Assignments.** An `Assignment` gives a position to a user, as `Primary` or `Acting`, from a start to an optional end.
  `POST /positions/{id}/assignments` starts one and `POST /assignments/{id}/end` ends one, with `organization.assignments.manage`.
  - Start and end are instants (`timestamptz`), and the end is excluded. The start defaults to now. "End now" counts from the next request.
    The server needs no time zone: the browser turns a chosen day into an instant. An instant in a body needs its offset (400 otherwise).
  - Either date may be in the past or the future, the end after the start (owner's decision, 2026-12-14): recording a departure late, or the import's start dates.
  - Ending takes an optional instant, now by default, and only brings the end closer. One that hasn't started yet is withdrawn: it ends at its start.
    One that has ended gets 409 (owner's decision, 2026-12-14).
  - A user holds a position once at a time, whatever the kinds: another assignment to it is refused (409 `organization.assignment.already_holder`;
    owner's decision, 2026-12-14).
  - A position may have several holders. A user has at most one primary assignment at a time: a second is refused (409 `organization.assignment.primary_exists`),
    unless the request says `replacePrimary`, which ends the current one at the new one's start, in the same transaction.
    A primary assignment that has already ended isn't replaced: a start before its end is `primary_exists` even with `replacePrimary`,
    as ending it again by hand is refused (owner's decision, 2026-12-15).
  - The user exists in the tenant and isn't deactivated. An invited user can be assigned. The task adds the lookups it needs to `IIdentityQueries`.
  - Its facts name the holder as they did then: the subject reads "name · position title", and the data holds the user's id and name.
    The name passes through the outbox and is hashed in the log, as an actor's name is (owner's decision, 2026-12-14).
  - **Done when:** two requests sent together can't give one user two primary assignments that overlap (a constraint or a lock per user: the test decides).
    The tenant's structure lock decides it: a constraint on periods would need `btree_gist`, an extension ADR-0004 doesn't list, and the test fails
    without the lock. Two deferred exclusion constraints back it where no extension is needed: among assignments with no end,
    one primary per user, and one per user and position.
  - Archiving a position is refused while it has a holder, now or later (409): B3 left that part of its archive rule to this task.
  - **Tests:** the standard four; several holders; `replacePrimary`; an ended assignment is no longer current; the race above;
    archiving a position with a current or future holder is refused.
- [x] **B5 Reading the org chart.** With `organization.read`:
  - `GET /units`: the whole tree in one query, each unit with its depth, its head, and its counts of positions and of vacant positions;
  - `GET /units/{id}`: its positions with their current holders;
  - `GET /positions`: keyset paging, filtered in SQL by unit (with or without sub-units), by *vacant*, and by a search on title and code that ignores accents;
  - `GET /positions/{id}`: its holders, current, future and past; since E6, the position it reports to and the active ones that report to it, with their units;
  - `GET /assignments?userId=`: a user's assignments.
  - Holders' names come from `IIdentityQueries`, in one call per page. Archived units and positions are left out unless asked for (`includeArchived=true`).
  - A position is vacant when it's active and has no current holder: one whose holders all start later, or have all left, is vacant.
    The tree sorts units by name, each naming its parent; `GET /positions` sorts by title, then id.
  - A withdrawn assignment isn't listed among a position's holders or a user's assignments: the user never held the position, and the audit log
    keeps it. `GET /assignments/{id}` still returns it, with the state `withdrawn` (owner's decision, 2026-12-14).
  - `GET /assignments?userId=` lists every assignment of the user, current, future and past, the latest start first, each with its state,
    with keyset paging as every list (owner's decision, 2026-12-14). That includes the past assignments of positions archived since:
    they're the user's history, and only a position without a holder, now or later, can be archived (B4).
  - `GET /assignments/{id}` serves the `Location` of a new assignment (B4; owner's decision, 2026-12-14).
  - **Done when:** no list filters or pages in memory, and a test that counts the SQL commands finds no query per row.
    Each read runs the same statements for a few rows as for many: the tenant's resolution, at most two of Organization's, one of Identity's.
  - **Tests:** the standard four; another tenant's units never appear; a cursor stays right when a row is added between two pages.
- [x] **B6 What other modules ask.** `IOrganizationQueries`, in Contracts: a user's assignments that haven't ended, with their position, unit path and dates;
  units' paths and names by id; positions by id; several users' current positions in one call; and Organization's **authz version**.
  That version is a counter per tenant in the `organization` schema. A change that can alter an access decision
  (an assignment, a unit's path) bumps it in the same transaction as the change.
  - **Done when:** Access can build a user's effective assignments from these queries alone ([ADR-0007](../adr/0007-authorization-scoped-rbac-positions.md)).
  - **Tests:** each such change bumps the version, and a rename doesn't; every query stays inside the tenant.

  *Done: the changes that bump the version are an assignment started, ended or withdrawn, a unit moved, and a position moved to another unit,
  which changes its holders' unit path. Names, codes, statuses, heads and reporting lines don't. `OrganizationDbContext` bumps it when it saves
  one of these changes, in the save's transaction, and refuses such a save outside a transaction, so the import (B7, B8) gets it with no code
  of its own. Each bump takes a value from a sequence rather than adding 1, so a version rolled back is never used again: the values grow, with gaps.
  A user's open assignments name things by id only, so the version covers every value in them; a withdrawn assignment is left out.
  Paths cross the module boundary as `ltree` text.*
- [x] **B7 Import: the CSV reader, units and positions.** `POST /api/v1/organization/import` takes the files `units` and `positions` (either or both)
  and `dryRun`, with `organization.import`.
  - The reader is our own code, in `Sgc.Shared.Infrastructure/Csv` (`CLAUDE.md` rule 7): UTF-8 with or without a BOM, `,` or `;` found from the header line,
    quoted fields, CRLF or LF. A file that isn't UTF-8 is refused with a code whose message says how to save it as "CSV UTF-8".
  - Columns: `units.csv` has `code`, `name`, `type`, `parent_code`. `positions.csv` has `code`, `title`, `unit_code`, `reports_to_code`, `unit_head`.
  - A code that exists is updated, and its unit moved if the parent changed. A new code is created. An import archives and deletes nothing.
  - The report gives, for each file, the rows to create, to update and unchanged, and each error with its file, line, column and a stable code.
    A dry run saves nothing. A commit with one error saves nothing. A commit is one transaction.
  - A commit raises the same facts as the same changes made by hand, and one `organization.chart.imported` with the counts and each file's SHA-256 (§1).
  - This is SGC's first upload (Phase 0 follow-up). The endpoint is multipart, calls `.DisableAntiforgery()` and still requires `X-CSRF: 1` (ADR-0006).
    `.claude/rules/backend.md` records the convention. A file has at most 5,000 rows and 2 MB.
  - **Done when:** importing the same files twice changes nothing the second time.
  - **Tests:** the reader alone (quotes, `;`, BOM, line endings, invalid UTF-8, a missing column, a header twice);
    the standard four; a dry run saves nothing; an unknown unit, a code twice in a file and a cycle of parents are reported with their line;
    a post without `X-CSRF` is refused; a file over the limit is refused.

  *Done: the import trims every cell. A row's code updates the active unit or position that has it, whatever the case; any other code creates one,
  an archived one's included (owner's decision, 2026-12-14). Every cell replaces the stored value, an empty one too: an empty `parent_code` moves
  the unit to the top, an empty `reports_to_code` clears the reporting line, and a `unit_head` that says no clears the head the position is,
  unless another row gives the unit a head. `unit_head` reads `1`, `true`, `yes`, `oui`, `wi` and `x`, or empty, `0`, `false`, `no` and `non`,
  whatever the case; anything else is `validation.format`, and a second head for one unit `organization.import.two_heads`.
  The report lists every error of every row, and counts only the rows without one. A file that doesn't read as CSV, or lacks a column, gets that
  error alone, and neither file is checked further. A dry run is the default; a commit with errors answers 200 with `saved: false`.
  Each commit is a row of `organization.chart_imports` (who, when, each file's hash and counts), whose aggregate raises `organization.chart.imported`;
  one that changes nothing is recorded too, its rows unchanged. A file over 2 MiB is a validation error of its field (`organization.import.file_too_large`),
  since the framework answers a form section over its limit with a bare 400; a request over 5 MiB gets 413 from the server (7 MiB since B8).*
- [x] **B8 Import: people, and the demo files.** The same endpoint takes `people`: `email`, `first_name`, `last_name`, `language`, `position_code`, `kind`, `start_date`.
  - Organization reads the assignments from it. It finds the users by email through `IIdentityQueries` (the task adds that query).
    In a dry run, an unknown email counts as "to invite".
    In a commit it is an error (`organization.import.user_not_found`): the wizard invites the people first (D7, E7).
  - A person may be on several lines. A line whose user already holds the position changes nothing. B4's rules apply.
  - `deploy/demo/bank/`: `units.csv` (12 units), `positions.csv` (30 positions), `people.csv` (6 people at `@demo.test` addresses) and `positions-invalid.csv` (one bad line).
    The names are fictional.
  - **Done when:** a test imports the demo files as the exit demo does, so they can't drift from the code.
  - **Tests:** the standard four; a second primary in the file is reported with its line; importing the people file twice changes nothing the second time.

  *Done: Organization requires four columns, `email`, `position_code`, `kind` and `start_date`, and ignores the others, which the wizard reads to
  invite (D7, E7). `IIdentityQueries.FindUsersByEmailAsync` finds users by address, whatever the case; an address two users share is
  `organization.import.user_ambiguous`. An address's shape is `EmailAddress.IsValid` (Kernel), which the invitations will use too.
  Owner's decisions (2026-12-15): `kind` reads `primary`, `principal`, `principale` or `prensipal`, and `acting`, `intérim`, `interim` or `enterim`,
  whatever the case; empty is primary, and anything else `validation.format`. `start_date` is a day, `YYYY-MM-DD`, and empty means now.
  The server stays in UTC with no zone of its own: the form sends `timeZone`, the browser's IANA name (required with `people`, `validation.format`
  when the server doesn't know it), and a day starts at its midnight there, at that day's own offset (`TimeZones.StartOfDay`, Shared.Infrastructure),
  and at its first instant when the clocks skip or repeat midnight. The image moved to `-chiseled-extra` for the zones' data, and the Host refuses to start
  without it (`AddTimeZoneDataCheck`); .NET keeps invariant globalization. A line whose user holds the position already (an assignment not ended now,
  whatever its kind or start) is unchanged; a deactivated user is B4's `user_deactivated` unless the line is unchanged; the same person and
  position twice in the file is `already_holder` on the later line; a primary while the user has one, in the file or stored, is B4's
  `primary_exists`. The import never ends or replaces an assignment. The report adds `people` (created, unchanged, to invite), and
  `organization.chart.imported` and `organization.chart_imports` the people file's hash and counts. A request may be 7 MiB, for three files of 2 MiB.
  Two addresses are the same whatever the case of their ASCII letters, and their other characters are compared as they are
  (`EmailAddress.Fold`): the query compares `lower(email COLLATE "C")`, so that the database's locale doesn't decide.
  The demo bank is "Banque Démo"; `DemoFilesTests` plays steps 2, 3 and 8 with its files.*

### C. Access module ([ADR-0007](../adr/0007-authorization-scoped-rbac-positions.md), [ADR-0028](../adr/0028-permission-reach-and-built-in-tenant-admin.md))

- [x] **C1 Scaffold the module** with `/new-module`: the `access` schema, its test project, the route group `/api/v1/access`, and its three permissions.
  `GET /permissions` returns the catalog (name, module, reach) with `access.roles.read`.
  - **Done when:** the endpoint lists every registered permission, the new modules' included.
  - **Tests:** the happy path and the 403.

  *Done: `GET /api/v1/access/permissions` returns `{ items }`, not paged: the catalog is fixed in code and small, as `GET /units` reads the whole tree.
  Each item has its `name`, `module` and `reach` (`orgUnit`, `tenant`, `everyUser`), in the ordinal order of the names. The Host registers Access
  after Organization, which it will ask. The `Initial` migration only creates the schema: roles come with C2.
  For the 403, the Phase 0 resolver now gives every signed-in user the catalog's EveryUser permissions, rather than every `….read` but the audit module's
  (project owner, 2026-12-15). For Phase 0's permissions that is the same set; it leaves out Phase 1's Tenant reads, `access.roles.read` and later
  `identity.users.read`, which were every user's until C7 otherwise. `sgc-admin` still holds everything.*
- [x] **C2 Roles, and the built-in Tenant Admin.** A `Role` has a name, a description, permissions, an optional template key, and a built-in flag.
  Endpoints under `/roles` list, read, create, change and delete, with `access.roles.read` and `access.roles.manage`.
  - A name is unique in the tenant. A permission must be in the catalog, and not an EveryUser one (400).
  - Tenant Admin has the fixed key `tenant_admin`. It can be renamed. It can't be deleted, and its permissions can't be changed (409).
    It holds every permission of the catalog by definition: nothing is stored. (ADR-0028 asks for a fixed key and doesn't name it.)
  - A role with assignments can't be deleted (409): moved to C4, which creates the assignments (project owner, 2026-12-15).
  - **Done when:** a permission registered after the role was created is held by Tenant Admin with no migration.
  - **Tests:** the standard four; the refusals above; the fact of a change carries the permissions before and after.

  *Done: the list is paged as F4 sets (`pageSize` 1–100, 50 by default), by name then id. Two names are the same whatever the case of their
  ASCII letters, as email addresses are: `Auditeur` and `AUDITEUR` are, `Équipe` and `équipe` aren't (project owner, 2026-12-15).
  The check runs under a per-tenant lock, and a unique index on `lower(name COLLATE "C")` backs it. A name and a description are one line, trimmed,
  of at most 100 and 500 characters, and the description may be empty. A request lists at most 500 permissions. A name given twice counts once,
  and they're stored sorted. Tenant Admin's permissions, as the API and its facts list them, are the catalog's but the EveryUser ones, which no role holds.
  A `PUT` on it sends that set, in any order, or gets 409 `access.role.permissions_fixed`. No endpoint creates Tenant Admin: `Role.CreateTenantAdmin`
  is there for C3's step, and Tenant Admin is the role whose template key is `tenant_admin`: no column of its own says so, so the two can't disagree.
  `PageCursor` moved to Shared.Infrastructure, for Organization's lists and this one.*
- [x] **C3 A tenant's default roles.** One internal step gives a tenant Tenant Admin and the five templates: Quality Manager, Author, Approver, Reader, Auditor.
  Each keeps its template key and is an editable copy. Their names are in the tenant's default language, from the backend's own texts in fr, ht and en.
  - The names are looked up by locale code: the runtime image has no ICU data (Phase 0 follow-up), so nothing here may need a `CultureInfo`.
  - The step can run again. It adds a template's new permissions to the roles that still carry its key. It removes and renames nothing.
  - It takes the roles lock and checks names as C2's endpoints do (`LockRolesAsync`, `IsRoleNameTakenAsync`), so that a user creating a role
    of the same name at that moment gets a 409, not the unique index's 500 (found with C2).
  - In Phase 1, Auditor holds `audit.read`, `audit.verify`, `access.roles.read` and `identity.users.read`.
    The other four are created empty and get their permissions with Phase 2's documents (§1).
  - Access's development seeder runs the step for the demo tenant at each start (A2).
  - **Done when:** a second run changes nothing, and a run after a template gained a permission adds it to an edited copy without touching the rest.
  - **Tests:** the above; a role whose key was removed is left alone; the three languages name the same roles.

  *Done: `access.role_template_grants` remembers what each template gave a tenant: that its copy was created, and the permissions it gave.
  A run creates the copies of templates it never gave, and gives a copy only the permissions its template gained since. So a copy the tenant deleted
  isn't created again, and a permission an administrator took away isn't given again (project owner, 2026-12-15). A template that a later release adds
  is created once for existing tenants, and a role whose template SGC no longer ships is left alone. Tenant Admin has no grant: it's created once.
  A template whose name another role already has is skipped, and tried again at the next run: Tenant Admin too, so a tenant that named a role
  `Administrateur` before the step has no Tenant Admin until it renames that role. SGC's facts have no actor:
  `RoleChanged.ChangedBy` became nullable for the permissions a template adds. The texts are a table in code (`RoleTemplates`), by locale code.
  Auditor holds `audit.read`, `audit.verify` and `access.roles.read`: `identity.users.read` waits for D6, which registers it (D6 added it).
  Only the development seeder runs the step so far (Follow-ups). `ApiHost` runs no seeder of the development tenant.*
- [x] **C4 Role assignments, and last-admin protection.** A `RoleAssignment` gives a role to a principal (`User` or `Position`), on a scope
  (the tenant, or an org unit with or without its sub-units), from `valid_from` to an optional `valid_to`.
  Endpoints under `/role-assignments` list (by role, principal or unit, keyset paging), create, change the end, and revoke,
  with `access.roles.read` and `access.assignments.manage`.
  - Revoking ends the assignment now. The row stays, for the history.
  - The principal and the unit exist (Identity's and Organization's Contracts). Tenant Admin is assigned at Tenant scope only.
  - When a role assigned on a unit holds Tenant-reach permissions, the response lists them: they give nothing there, and the UI says so (ADR-0028).
  - **Last-admin protection (ADR-0028):** a tenant keeps at least one Tenant Admin assignment made directly to an active user, with no end.
    Revoking or end-dating the last one is refused (409 `access.role_assignment.last_admin`). Assignments to positions don't count.
    `IAccessQueries`, in Contracts, tells Identity whether a user holds that last assignment (D5).
  - A role with assignments can't be deleted (409), moved from C2 (project owner, 2026-12-15). A foreign key from the assignments to the roles backs it.
  - A change bumps Access's authz version, a counter per tenant in the `access` schema, in the same transaction.
    If C5's cache holds the roles' permissions, a change of a role's permissions (C2) bumps it too, and Tenant Admin's stay read from the catalog,
    so that a permission a deployment adds is held at once (found with C2).
  - **Done when:** two administrators who revoke each other at the same moment leave one of the two assignments.
  - **Tests:** the standard four; Tenant Admin on a unit is refused; the last-admin refusals; the race above.

  *Done: `GET`, `POST /api/v1/access/role-assignments`, `PUT /{id}/end` and `POST /{id}/revoke`. A grant names its principal as `principalType`
  and `principalId`, and its scope as `unitId`, a required member that is `null` for the tenant, with `includeSubUnits`. Decisions of the project owner
  (2026-12-16): changing the end moves it later, earlier, or removes it, while the assignment hasn't ended, and a new end is never in the past;
  an ended one stays ended. A grant to an archived position or on an archived unit is refused, and so is one that overlaps the same role, principal
  and scope, or a later end, or none, that would make it overlap one. A role that any assignment points to can't be deleted, ended ones included: the foreign key keeps them as history.
  For last-admin protection, an assignment counts when it gives Tenant Admin directly to a user whose status is Active, has started, and has no end.
  Revoking one that hasn't started withdraws it, as B4's assignments, and the list leaves it out. Every write takes the roles lock, which serializes
  the revokes of the Done-when; a unique index on grants with no end backs the overlap rule. The response lists, on a unit, the role's Tenant-reach
  permissions as `ineffectivePermissions`, and names the principal and the unit from the Identity and Organization modules, once per page.
  `AccessDbContext` bumps Access's authz version (`access.authz_versions`, from a sequence) when it saves a role assignment or a role's permissions,
  and refuses such a save outside a transaction, as Organization's. `IAccessQueries.HoldsLastTenantAdminAssignmentAsync` answers D5.
  No endpoint reads one role assignment by id, so a grant's 201 has no `Location`.*
- [x] **C5 Evaluation.** `AccessPermissionResolver` implements `IPermissionResolver` as ADR-0007 and ADR-0028 set it.
  - An EveryUser permission is held by every signed-in, active user. A Tenant one needs an active assignment at Tenant scope.
    An OrgUnit one, at an endpoint, needs one in any scope.
  - The principals are the user and the positions the user holds now, primary or acting.
  - A user's effective assignments are cached under `t:{tenant}:authz:{user}:{version}` (ADR-0007).
    The version joins Access's counter and Organization's, read on each request.
    This adds `Microsoft.Extensions.Caching.Hybrid` (MIT), which ADR-0007 names: the pull request justifies it and the license gate checks it.
  - The cache keeps each assignment's dates, and a check compares them with the clock: an assignment that ends gives nothing after its end, with no write.
  - The resolver also lists a user's permissions in one pass, and `GET /bff/user` uses that list (Phase 0 follow-up).
  - The task builds and tests the resolver in the Access module. C7 puts it in the Host.
  - **Done when:** the tests below pass, and `GET /bff/user` costs the same number of SQL commands whatever the catalog's size.
  - **Tests:** a matrix of the principal (the user, a primary position, an acting position), the scope (tenant, the unit, an ancestor with and without sub-units, a sibling)
    and the dates (current, ended, not started), under a fake clock; a moved unit, an ended assignment and a revoked role each change the answer on the next request.

  *Done: `IPermissionResolver` gains `ListPermissionsAsync`, which `GET /bff/user` calls once; the Phase 0 resolver implements it too.
  Each request reads the user by primary key, then Access's and Organization's authz versions, and finds the user's effective assignments in HybridCache
  under `t:{tenant}:authz:{user}:{access version}.{organization version}`. A miss reads them in three statements (the user's positions, the role
  assignments with their roles' permissions, the scope units' paths) and caches them for 10 minutes. The resolver is scoped, so a request reads that once
  whatever the number of checks: 3 statements on a hit, 6 on a miss, and `GET /bff/user` runs 6 in all with a catalog of any size.
  The cache keeps the assignments that haven't ended, future ones included, with their dates. A role assignment made to a position gives its role
  from the later of the two starts to the earlier of the two ends. Tenant Admin's permissions aren't cached: they're read from the catalog at each check.
  The user's status isn't cached either, since no version covers it: a deactivated user, or one the tenant doesn't have, holds nothing, EveryUser permissions
  included. An assignment made on a unit before it was archived keeps giving its role there: the scope is the unit's path, whatever its status
  (project owner, 2026-12-18). A miss is read with the request's own DbContext, then stored, rather than through HybridCache's shared factory,
  which runs the first request's factory for every request waiting on the key, so a request could read through another's DbContext after it ended.
  The request's first read must come before its handler writes, as the endpoint's check does: inside the transaction of a move, which writes the paths
  before the save that bumps the version, it would cache uncommitted paths under the committed version.
  `EffectiveAssignments.HoldsOn` decides on a unit's path, for C6. `Microsoft.Extensions.Caching.Hybrid` 10.11.1 (MIT, about 100 KB, nothing transitive
  that .NET 10 doesn't ship): 11.x would bring 11.0 copies of the framework's `Microsoft.Extensions.*`. The resolver isn't registered in the Host yet (C7).*
- [x] **C6 Resource checks and scope filters, applied to Organization.**
  - A handler calls `IAuthorizationService` with an org unit's path and a permission. The requirement and resource types are shared, and so is the handler:
    it asks the registered `IPermissionResolver`, which Access's replaces in C7 (project owner, 2026-12-18). Organization needs no reference to Access,
    and with Access's resolver the resource checks reuse the read of the endpoint's check (C5).
  - `IPermissionResolver` gives where a user holds a permission, for `unit_path <@ ANY(@paths)` in SQL (ADR-0007). Access's resolver answers from C5's
    cached assignments; the Phase 0 resolver answers "the whole tenant" for what it grants.
  - Organization's writes check the unit: its parent for a new unit, the unit and both parents for a move, both units for a position that changes unit,
    the position's unit for an assignment. A top-level unit needs the permission at Tenant scope. Starting a primary assignment that replaces
    the user's current one also needs the permission on that position's unit, as a move needs both parents. A move needs it on the unit itself too,
    so that a role on two units without their sub-units doesn't carry a sub-unit it can't change from one to the other (project owner, 2026-12-18).
  - `GET /units` tells, for each unit, whether the user may manage its structure and its assignments, computed in SQL.
  - A denial on a resource is logged with its reason, and not audited (ADR-0007).
  - **Done when:** a user with a role on one branch changes that branch and its sub-units, and gets 403 on a sibling.
  - **Tests:** the above for each write; the flags of `GET /units` match what the writes allow; the denial's log entry.

  *Done: `IPermissionResolver.FindScopeAsync` gives a `PermissionScope`: the whole tenant, nowhere, or units' paths, those covered with their sub-units
  and those covered alone. A handler calls `AuthorizeOnUnitAsync(user, permission, OrgUnitResource)`, with a unit's path or the top level, and the shared
  handler decides with `PermissionScope.Covers`, which matches ltree's `<@`: one scope serves the checks and the SQL, so the two can't disagree.
  A refusal is the endpoint check's own 403, `authorization.permission_missing`, whose message ("You don't have permission to do this") fits it,
  so no string is added. It's logged at Information with the permission, the unit's path (ids only) and the reason: `NotHeld`, `TenantScopeRequired`
  or `OutsideScope`. Each write checks after its 404s, before the domain's rules and its first write, under the structure lock. A move checks the unit,
  its current parent and its new one, the top level standing for no parent, so moving a unit from or to the top needs Tenant scope. `GET /units` adds
  `canManageStructure` and `canManageAssignments` to each unit and `canManageTopLevel` to the tree, in the same statement: each flag is an `EXISTS`
  on the units the scope covers (`path <@ ANY(@subtrees) OR path = ANY(@units)`). `EffectiveAssignments.HoldsOn` became `ScopeOf`.
  The tests run Access's resolver for users of the tenant and keep Phase 0's for `TestUser.Admin()`, which sets them up (`AdminOrAccessResolver`, which C7 deletes).*
- [x] **C7 Switch over.** The Host registers Access's resolver. `TemporaryPermissionResolver` is deleted, with its tests and the five `PHASE-1` markers in `backend/src`.
  - Register `AccessPermissionResolver` once per request, with `IPermissionResolver` forwarded to it, so that C6's resource checks reuse the read
    the endpoint's check made before the handler wrote (C5). `AddPermissionAuthorization<T>` registers the type as `IPermissionResolver` only.
  - The three endpoints marked for Tenant scope (`UpdateBranding`, `ListAuditEntries`, `VerifyChain`) need nothing more: their permissions' reach does it.
  - The dev realm loses the `sgc-admin` role, and nothing reads the `roles` claim. Access's seeder gives `admin@demo.test` Tenant Admin at Tenant scope (needs D1).
  - `ApiHost` runs the real Access module: `TestUser.Admin()` holds Tenant Admin through a role assignment, `TestUser.Reader()` has no role. Its `PHASE-1` marker goes,
    and so does C6's `AdminOrAccessResolver` (tests).
  - With Access's resolver, `TestUser.Reader()` must be a user of the tenant to hold the EveryUser permissions: a test user the tenant doesn't have holds nothing (found with C6).
  - `.claude/rules/backend.md` describes the reach, the resolver and the resource check. The README's accounts table says what each account can do now.
    Comments that explain Phase 0's rule by `sgc-admin` are rewritten.
  - **Done when:** `git grep -P "PHASE-1|TemporaryPermissionResolver|sgc-admin(?!-api)" -- . ':!docs'` finds nothing, and Phase 0's exit demo still passes.
  - **Tests:** a role with `tenancy.branding.manage` assigned on a unit can't change the branding, and one with `audit.read` on a unit can't read the log;
    a user with no role gets 403 on every endpoint whose permission isn't EveryUser.

  *Done: `AddAccessModule` calls `AddPermissionAuthorization<AccessPermissionResolver>()`, which registers the resolver once per request and forwards
  `IPermissionResolver` to the same instance; a second registration still throws. Identity no longer registers a resolver. The session drops
  the identity provider's `roles` claim, and the dev realm has no role or roles mapper of its own: its users keep the realm's default roles only.
  Access's development seeder gives `admin@demo.test` Tenant Admin at Tenant scope after the default roles, through `RoleAssignment.Grant`, so the grant
  has its audit fact with no actor. It does so once: if the account ever had that grant, even revoked, it gives nothing, as C3 keeps an administrator's
  removal of a default role. The tests' `TestUser` is a class of its own: each tenant a test host serves gets its own administrator and reader,
  added as users by the database's superuser, and the administrator gets Tenant Admin through a role assignment (`TestUser.AddToTenantAsync`).
  Their ids are `host.AdminId` and `host.ReaderId`. `BffHost` runs the Organization and Access modules, for the resolver and the seeder.
  The no-role test reads the real Host's endpoints and the catalog's reaches. A session whose user the tenant doesn't have, or a deactivated user's,
  now gets 403 `authorization.permission_missing` on every endpoint, `GET /bff/user` included, where it got 404 `identity.user.not_found`, which
  the SPA reads as signed out: D5's session validation turns it into a 401.*
- [x] **C8 (stretch) "Why can Jean do this?"** `GET /explain?userId=&permission=&unitId=` lists the role assignments that give it:
  the role, the principal (the user, or which position) and the scope. It needs `access.roles.read`.
  - **Tests:** the standard four; one case for each kind of principal.

  *Done: `GET /api/v1/access/explain`. Decisions of the project owner (2026-12-18):
  - **What it lists:** every role assignment in force now whose role holds the permission, made to the user or to a position they hold.
    Each is marked whether it gives the permission here, and if not, why: `tenantScopeRequired` (a Tenant permission on a unit, ADR-0028)
    or `outsideScope` (a scope that doesn't cover the unit). Those that give it come first. Ended and future ones aren't listed.
  - **The unit:** `unitId` is optional. Without it, the answer is the endpoint's question, as `GET /bff/user` answers it. With it, an OrgUnit
    permission is asked on that unit, as a resource check asks. A Tenant or EveryUser permission doesn't depend on a unit, so the unit is ignored
    and not even looked up.
  - **Always 200, with a `basis`:** `everyUser` (no role assignment listed, and nothing read), `deactivated` (`held` is false, and the assignments
    that would give it are listed with `userDeactivated`, while one that wouldn't anyway keeps its own reason), or `roleAssignments`.
  - **Positions:** a role assignment made to a position names the user's assignment to it (its kind, its dates and the position's unit), and gives
    from the later of the two starts to the earlier of the two ends (`givesFrom`, `givesTo`).

  It reads the user's effective assignments as the resolver does, with each one's source now kept (`EffectiveAssignment.Source`, `Through`),
  and decides with `EffectiveAssignments.Explain`, which a unit test holds to `Holds` and `ScopeOf`: the explainer and the checks can't disagree.
  It reads the database rather than the resolver's cache. A user or unit the tenant doesn't have is a 404 with C4's codes
  (`access.role_assignment.user_not_found`, `unit_not_found`), and a permission outside the catalog a 400 (`access.role.permission_unknown`),
  so no message is added. The API document no longer lists `null` among an enum's names when the enum's first use is nullable
  (`ApiDocumentTransformers`), which the generated client typed as one of its values. E12 shows it.*

### D. Users and invitations ([ADR-0027](../adr/0027-keycloak-sends-the-invitation.md), [ADR-0006](../adr/0006-authentication-keycloak-oidc-bff.md))

- [x] **D1 Development users exist before they sign in.** The dev realm gives `admin@demo.test`, `author@demo.test` and `reader@demo.test` fixed ids,
  and gains `outsider@demo.test`, which SGC never knows. Identity's seeder creates the three local users, `Active`, keyed by the issuer and those ids (A2).
  - **Done when:** on an empty database, the administrator's first sign-in finds the seeded user and creates none.
  - **Tests:** `KeycloakFixture` shows that a realm imported at startup keeps the ids of the file (ADR-0027 left this untested); the seeder run twice changes nothing.

  *Done: `DevelopmentUsersSeeder` (Identity, `IDevelopmentTenantSeeder`) keys the users on `IdentityProvider:Authority`, the issuer Keycloak's tokens carry,
  and on the realm file's ids, which `DevRealmTests` checks against its list. It keeps a user it finds as it is. `User.CreateActive` makes them;
  `LastSignedInAt` becomes optional, since they haven't signed in yet, as D3's invited users won't have.
  Decisions approved with the plan (2026-12-15): seeding raises no audit fact, since nobody acts; a first sign-in is one by a user who never signed in
  before, whether it creates them or finds them, so the administrator's first sign-in still reads `firstSignIn`. Until D4, `outsider@demo.test`'s
  first sign-in still creates a user. A developer's existing volumes keep users keyed on Keycloak's earlier ids: the README says to delete both.*
- [x] **D2 The identity provider's admin port.** `IIdentityProviderAdmin` in Identity: create a user or find one by email, send the set-up email,
  enable and disable a user, end a user's sessions. One adapter calls Keycloak's Admin REST API with `HttpClient`, with no package
  ([ADR-0013](../adr/0013-ports-and-adapters-for-deployment-parity.md)).
  - The realm gains the client `sgc-admin-api`: confidential, service account only, `fullScopeAllowed` off, the role `manage-users` alone, the client scope `kc-admin-api`.
  - `IdentityProvider:Admin:ClientSecret` is checked at startup and never logged. The AppHost generates it in development, and the images' smoke test passes one.
  - A failure of Keycloak becomes an `Error` with a stable code. Keycloak's response body never reaches the client.
  - **Done when:** each method of the port passes against a real Keycloak with the dev realm.
  - **Tests:** contract tests with `KeycloakFixture`; the service account gets 403 on clients, roles and the realm; without `kc-admin-api` the Admin API answers 401,
    so a realm that loses the scope fails a test and not an invitation.

  *Done: decisions of the project owner (2026-12-19):
  - **A 503 error kind.** The Kernel gains `ErrorKind.Unavailable` (503), for a service SGC depends on that failed or couldn't be reached.
  - **One call creates or finds.** `CreateOrFindUserAsync` creates the user, and on Keycloak's 409 finds the one with that address (`exact=true`,
    whatever the case), which it returns unchanged, with `Created` false. Updating a found user's names or language is D3's question.
  - **Disabling sends `enabled` alone,** and a contract test checks that the names, the address and the locale stay, since a partial update cleared
    the names in Keycloak 24.0.2.
  - **Mailpit runs beside the tests' Keycloak,** on a network of their own where it's `mailpit`, as the realm file says: D3, D8 and F2 read its emails too.

  The adapter, `KeycloakIdentityProviderAdmin`, derives the token endpoint and the Admin API (`…/admin/realms/{realm}/`) from `IdentityProvider:Authority`,
  since the token must carry the Admin API's URL as its audience. Another authority doesn't stop the Host, since signing in works with any
  OpenID Connect provider (ADR-0006): the port is then `UnsupportedIdentityProviderAdmin`, whose every call logs an error and is unavailable.
  `KeycloakAdminToken` keeps the service account's token until 30 seconds before it expires, has one request ask at a time, whose token or failure
  every call waiting for it shares, and is asked again once on a 401. Each call is one attempt, with one deadline of 10 seconds for all its requests
  (the token, the second attempt after a 401, the search after a 409): `identity.provider.unavailable` (503) for a network failure, a timeout, a 5xx,
  a 429 or a refused client, `identity.provider.user_not_found` (409) and `identity.provider.refused` (409, Keycloak's 400). The log keeps the operation,
  the status, the subject, and a refusal's field and key in plain words; the HTTP client's logs, their scopes and its spans leave out the query string,
  where the search puts the address (checked).
  No health check calls Keycloak. Found against Keycloak 26.8.2: a realm imported at startup has the scope `kc-admin-api`; without the scope mapping of
  `manage-users` every call is a 403; `basic` and `kc-admin-api` give a token with no personal data; the set-up link carries only the action token,
  whose `azp` is `sgc-web`, and no `client_id`; a wrong secret is `unauthorized_client`; Keycloak keeps `locale: ht` before the realm supports it (D8).
  The realm file's service account has no `id`, so `DevRealmTests.Accounts()` lists the accounts people sign in with.*
- [x] **D3 Invite a user.** `POST /api/v1/users/invitations` takes an email, a first name, a last name and a language (the tenant's default if none),
  with `identity.users.manage`. It follows ADR-0027's steps.
  - It creates the Keycloak user, or reuses the one with that email. It saves the local `User` as `Invited` and raises `UserInvited` in the same transaction.
  - A handler of `UserInvited` asks Keycloak to send the email: `VERIFY_EMAIL` and `UPDATE_PASSWORD`, `client_id=sgc-web`, for `Identity:InvitationLifetime` (7 days by default).
  - `POST /api/v1/users/{id}/invitation/resend` sends a new link while the user is `Invited`.
  - Both names are required: Keycloak's set-up stalls without them. The language is one the tenant enables.
    An email the tenant already has is refused (409 `identity.user.email_taken`).
  - The realm's `sgc-web` client gets SGC's public origin as its home URL, so Keycloak's last page links back.
  - An invited user doesn't count for last-admin protection (C4; owner's decision, 2026-12-16): `IIdentityQueries.UserSummary` tells `Invited`
    from `Active`, and `RoleWrites.CountingAdminAssignmentsAsync` counts `Active` users only. An invited user may still be given a role.
  - **Done when:** if Keycloak fails, nothing is saved; if the save fails after Keycloak created the user, a second try reuses that user.
  - **Tests:** the standard four, with a fake port; the two failures above; the handler run twice sends again and breaks nothing.

  *Done: decisions of the project owner (2026-12-19):
  - **A picked language is the user's own.** The language the administrator picks becomes the user's `Locale`. Without one, the invitation is in
    the tenant's default and `Locale` stays empty, so the user follows the tenant's default.
  - **An account Keycloak has already is taken unchanged** (ADR-0027): the port stays as D2 made it, and the local user gets the invitation's names.
  - **The address is unique per tenant under a lock:** a check before Keycloak, then a check again under the tenant's `identity.users` advisory lock.
    The unique (tenant, issuer, subject) index backs it. There's no index on the address.
  - **`UserInvited`'s audit entry** has the user and their name as subject, the administrator as actor, and the language and whether the account
    existed as data. Never the address.

  `UserInvitations` takes the language from the request or `ITenancyQueries.GetLocalesAsync` (new), calls Keycloak outside any transaction, then saves
  the user under the lock, keyed on `IdentityProvider:Authority` without a final slash. `InvitationEmailHandler` sends the email for `UserInvited`
  and for `UserInvitationResent`, which a resend raises (202, audited as `identity.user.invitation_resent`). It skips a user who isn't `Invited` any more.
  Keycloak unavailable is retried by Wolverine; a refusal goes to the dead letters, and the user stays invited.
  `UserStatus` moves to Identity.Contracts, and `UserSummary` carries it. An id the tenant doesn't have is `identity.user.unknown` (404), since the SPA
  treats `identity.user.not_found` as signed out. A name refuses the characters Keycloak's `person-name-prohibited-characters` refuses, with a field's code:
  against Keycloak 26.8.2 it refuses exactly those 24 (`<>&"$%!#?§;*~/\|^=[]{}()`) and takes every other printable ASCII character and the accents
  tried (`IdentityProviderAdminTests`). Two names of 100 characters make a display name cut to its 200. `sgc-web`'s home URL is `http://localhost:3000/`,
  and `InvitationFlowTests` follows a real email's link through Keycloak's pages: the address is verified, the password chosen, and the last page
  links back to SGC. Until D4, an invited user's sign-in is refused with `identity.user.deactivated`.*
- [x] **D4 Only an invited user signs in.** `SignInUser` finds the user by issuer and subject and never creates one.
  - An `Invited` user becomes `Active` at the first sign-in. A `Deactivated` one is refused, as today.
    An unknown one is sent to `/?error=identity.user.not_invited`, and the landing page shows its message in fr, ht and en.
  - `.claude/rules/backend.md` (Authentication) is updated.
  - **Done when:** `outsider@demo.test` can't sign in, and creates no user.
  - **Tests:** against a real Keycloak: the outsider is refused, an invited user's first sign-in activates them, and a seeded user signs in.

  *Done: decisions of the project owner (2026-12-19, and 2026-12-21 for the first):
  - **A refused sign-in ends the account's Keycloak sessions too,** for `identity.user.not_invited` and `identity.user.deactivated` alike.
    Otherwise Keycloak signed the same account in again at each attempt: the person could never sign in with another account, nor a shared
    computer's next user. `SignInUser` ends them through D2's admin port (`EndSessionsAsync`), then the browser lands on `/?error=…`.
    Sending the browser through Keycloak's end-session endpoint was decided first, then dropped (2026-12-21): its URL carries the ID token,
    which ADR-0021 lets reach the browser at sign-out only. The admin port ends every session of the account, on every browser; if it fails,
    the refusal stands and a warning says the sessions remain.
  - **The activation is decided under the users lock now.** D4 is the first time a sign-in writes a user's status. An invited user's first sign-in
    takes D3's `LockUsersAsync`, reads the user again, then decides, so a deactivation saved meanwhile is never undone. D5 takes the same lock
    (see D5). An active user's sign-in doesn't write the status, and takes no lock.
  - **The message** names the account rather than the person ("Ce compte n'est pas invité…") and says to sign in with the invited account,
    or to ask for an invitation.

  The first sign-in is `identity.user.signed_in` with `firstSignIn`, and no other fact (§3). `User.SignInFirstTime` is gone: tests save users who signed in
  with `SignedInUsers.Create`. The refusal's log names the account by its subject; when the token's issuer isn't the configured one, under which users
  are invited and seeded, an error names both, since nobody could sign in. Tested against Keycloak 26.8.2: the outsider is refused, creates no user and
  publishes nothing, and the next attempt shows Keycloak's sign-in form, where another account signs in; a deactivated user goes the same way
  (`SignInRefusalTests` checks, with the port in memory, which refusals end sessions, and that a failure leaves the refusal as it is);
  `InvitationFlowTests` signs the invited user in with the password they chose, which activates them, and a resend is then 409
  `identity.invitation.not_pending`. A sign-in that waits for the users lock decides on the row as the lock leaves it.*
- [x] **D5 Deactivate and reactivate.** `POST /api/v1/users/{id}/deactivate` and `/reactivate`, with `identity.users.manage`.
  - Deactivating sets the status and raises `UserDeactivated`. Its handler disables the Keycloak user and ends their Keycloak sessions.
    It withdraws an invitation too: the link stops working (ADR-0027).
  - The session cookie's validation reads the user's status on each request, by primary key, and ends the session of a user who isn't `Active` (Phase 0 follow-up).
    C5's resolver reads it on each request too, and gives a deactivated user nothing: the two reads could share one per request.
    It ends the session of a user the tenant doesn't have too: since C7 such a session gets 403 on `GET /bff/user`, which the SPA doesn't read
    as signed out, where it got 404 `identity.user.not_found`.
  - Deactivating and reactivating take Identity's users lock (`LockUsersAsync`), as an invited user's first sign-in does since D4, and read the user
    under it: otherwise a first sign-in and a deactivation sent at the same moment could leave the withdrawn invitee active.
  - Refused with 409: deactivating oneself, and deactivating the user who holds the last Tenant Admin assignment that counts (`IAccessQueries`, ADR-0028).
    A deactivation and a revoke of another admin's assignment sent at the same moment could each pass, since each reads what the other module
    committed: serialize them, such as with Access's roles lock taken in both transactions (found with C4).
  - Reactivating gives back `Active`, or `Invited` for a user who never signed in, and enables the Keycloak user.
  - The user's assignments and role assignments stay (§1).
  - **Done when:** a deactivated user's next request gets 401, on any instance of the Host.
  - **Tests:** the standard four; the two refusals; the next request of an open session gets 401; reactivating a user who never signed in gives `Invited`.

  *Done: decisions of the project owner (2026-12-25):
  - **A deactivation takes Access's roles lock too,** after Identity's users lock and always in that order. Access.Contracts publishes the lock's name
    (`AccessLocks.Roles`), and `LockTenantAsync` (Shared.Infrastructure) takes any tenant lock by its name. A revoke sent at the same moment waits,
    then sees the users' status as the deactivation left it, so one of the two is refused.
  - **The session's validation and the resolver each read the status,** by primary key. Sharing one read would need a copy per request, which a write
    in the same request could make stale (Follow-ups).
  - **The audit entries' data:** `identity.user.deactivated` records `previousStatus`, so `invited` shows a withdrawn invitation,
    and `identity.user.reactivated` records `status`. The user and their name are the subject, the administrator the actor.
  - **One Keycloak realm for several tenants** is a risk of the disabled account, left to the SaaS realm's ADR (Follow-ups).

  Both endpoints answer 204. The refusals are `identity.user.self_deactivation`, `identity.user.last_tenant_admin` (its message says to give the role
  to the successor first, as ADR-0028 asks), `identity.user.already_deactivated` and `identity.user.not_deactivated`, all 409.
  `ProviderAccountHandler` takes both events and reads the status rather than trusting the event, since each has its own queue: it reads it again after
  its calls and starts over if it changed, so the last call always leaves the account as the status says. Keycloak unavailable is retried
  by Wolverine; a refusal or a missing account goes to the dead letters, and SGC refuses the user by itself all the same.
  Once the lock is held, both endpoints read the administrator's own status again (403 `identity.user.deactivated`): an administrator deactivated while
  their request waited could otherwise reactivate themselves. D3's email handler now retries a refusal too, since Keycloak refuses a reactivated
  invitee's email until their account is enabled again.
  `SessionCookieEvents` ends the session of a user who isn't `Active` or whom the tenant doesn't have. Tested against Keycloak 26.8.2
  (`DeactivationFlowTests`): two Hosts on one database answer 401 at the next request, the account is disabled without a session and Keycloak's form refuses
  the right password, an invitation's link stops working, and both work again after the reactivation.*
- [x] **D6 The users list, a user, and the lookup.**
  - `GET /api/v1/users`: keyset paging, a status filter and a search on name and email in SQL, with `identity.users.read`.
    Registering that permission, add it to Auditor's template (`RoleTemplates`, C3): the step's next run gives it to the tenants' Auditor copies.
    Each row carries the user's current positions, asked from `IOrganizationQueries` once per page.
  - `GET /api/v1/users/{id}`: the user, with the last sign-in.
  - `GET /api/v1/users/lookup?q=`: id, name and email of at most 20 users who aren't deactivated, from 2 characters, with `identity.users.lookup`.
  - **Done when:** the pickers of E4 work for a user who has no role.
  - **Tests:** the standard four; the lookup returns no deactivated user and nothing of another tenant.

  *Done: decisions of the project owner (2026-12-26):
  - **A search looks for each word typed,** in the name or the address, in any order. Names are stored first name first, so "Joseph Marie" finds Marie Joseph.
  - **Without a status filter the list has every user,** deactivated ones too, each with their status. `status` can be repeated.
  - **The lookup gives first the names with a word that starts with the text.** By name alone, twenty Adrianas would hide Ana.
  - **Showing the invitations whose email never left is a task of its own,** D9: it writes, and D6 only reads.

  `search` and `q` ignore case and accents, take `%` and `_` literally, and hold at most 100 characters and 10 words. The page is read through a new index
  on (tenant, name, id). `identity.users.manage` doesn't include `identity.users.read`: Tenant Admin has both. A user's past positions and their role
  assignments keep their own endpoints (B5, C4). The lookup's 20 users may not be all: E4's picker says to type more.
  Measured with 10,000 users in one tenant, on a developer's machine: a page or a lookup answers in 50 to 70 ms, of which about 40 are any request's own,
  and a 10-word search in 150 ms.*
- [x] **D7 Invite the people of a file.** `POST /api/v1/users/invitations/import` takes the `people` file of B8 and `dryRun`, with `identity.users.manage`.
  It reads `email`, `first_name`, `last_name` and `language`, and ignores the other columns.
  - A dry run reports the people to invite, those who are users already, and the errors by line. A commit invites each new person as D3 does.
  - Importing the file sends the invitations at once (§1).
  - **Done when:** a commit sent again after a failure skips the people already invited, and nobody gets a second email.
  - **Tests:** the standard four; a bad address and a language the tenant doesn't enable are reported with their line; the retry above.

  *Done: decisions of the project owner (2026-12-26):
  - **A commit invites at most 100 people,** in the file's order, each saved on their own, and says how many are left. The wizard sends the file again
    while people are left and the last commit invited someone. One long request could outlast a proxy's timeout, and the count shows the progress.
    A commit also stops inviting after 30 seconds, for a slow Keycloak.
  - **When Keycloak is unavailable, the commit stops there,** with `identity.provider.unavailable` and no line. When Keycloak refuses one person,
    their line gets the error and the others are invited: those refused don't count among the 100.
  - **A person on several lines gets one invitation,** from their first line. A later line gives the same names and language, to the letter,
    or leaves them empty: anything else is `identity.invitation.conflicting_line`.
  - **SGC refuses the addresses Keycloak refuses,** in `EmailAddress.IsValid`, so by hand (D3), in the org chart's import (B8) and here:
    an accent or one of `"(),:;<>[\]` before the `@`, a misplaced dot, a `_` or a letter past U+017F in the domain, more than 255 characters.
    `IdentityProviderAdminTests` compares the two, character by character.

  The report is `toInvite`, `alreadyUsers`, `invited` and `errors` (`line`, `column`, `code`); a dry run is the default. A file with an error invites nobody.
  A line whose address a user has already, whatever their status, is skipped, and its names and language aren't read. Each invitation is audited as by hand:
  the import has no fact of its own, and the org chart's records the file's hash. `CsvUpload` (Shared.Infrastructure) holds what both uploads share.
  Measured through Keycloak, on a developer's machine, in a tenant of 10,000 users: 500 people take 20 seconds, in five commits of 4 seconds,
  and their dry run 0.1. An index on the addresses saved less than a tenth, so there's none.*
- [x] **D8 The invitation's text, in three languages.** The dev realm gets `localizationTexts` in `fr`, `ht` and `en`: the subject, the text and HTML bodies,
  the labels of the two actions, and for `ht` the units of the link's lifetime ("7 jou"), which ADR-0027 left untested. `supportedLocales` gains `ht`. No theme file.
  - **Done when:** an invitee whose language is `ht` gets the email in Haitian Creole, lifetime included. The pull request lists the Creole under "Creole review needed".
  - **Tests:** the three languages have the same keys; the realm supports the three locales.

  *Done: decisions of the project owner (2026-12-26):
  - **The Creole text words the lifetime itself,** from its minutes: "7 jou", rounded down to whole days, "mwens pase yon jou" below one,
    "plis pase 30 jou" above 30. Keycloak ignores a realm's text for the units, which ADR-0027 left untested: with them, the Creole email still said "7 jours".
  - **The labels of the two actions are left out.** The email says "choose your password" and doesn't list Keycloak's actions, and Creole labels
    would show in the middle of Keycloak's French pages.
  - **Keycloak's pages and its "forgot password" email in Creole are a separate task** (Follow-ups).

  The body names the organization by the realm's display name. The subject can't: Keycloak gives it no value. A fourth key, `locale_ht`, names Haitian Creole
  in the list of languages on Keycloak's pages, which showed "ht". The tests read the email Keycloak sends in each language, whole,
  and the Creole lifetime from 12 hours to 31 days. The email says that the link works once: `InvitationFlowTests` opens a used one again.*
- [x] **D9 The invitations whose email never left.** When Keycloak refuses the set-up email, or stays unreachable past Wolverine's retries, the message goes
  to the dead letters and the administrator sees nothing: the user stays invited, and sending the invitation again is the remedy only if someone notices.
  A user deactivated before their first email went out, then reactivated, is invited without a link too (D5). (Owner's decision of 2026-12-26, with D6; before E8.)
  - A user records when the provider last took their invitation's email: `SendInvitationEmail` writes it, and sending the invitation again starts over.
    `GET /users` and `GET /users/{id}` give it, for E8 to show.
  - **Done when:** an administrator sees which invited users never got an email, and sending the invitation again clears it.
  - **Tests:** the standard four on the changed answers; an email that fails leaves the user without the date, and the next one that leaves sets it.

  *Done: decisions of the project owner (2026-12-26):
  - **Two dates:** when the invitation was last asked for, and when its email left. With the second alone, someone invited ten seconds ago would look like
    someone whose email failed, since the retries last about 6 minutes.
  - **`GET /users?invitationSent=false`** lists the invited users whose email hasn't left, and `true` those whose email has.
  - **An email that has left isn't sent a second time** when its message is handled again: the handler skips a user who has the date. Until now it sent
    a second one (D3). Sending the invitation again clears the date, so it does send another, even while the last email is on its way out.

  `users` gets `invitation_requested_at` and `invitation_email_sent_at`. Both answers give `invitation`, `{ requestedAt, emailSentAt }`, for an invited user,
  and `null` for any other: they signed in, or the invitation is withdrawn. A deactivation keeps the dates, since unexpired links work again after a reactivation (D5).
  The audit log has no new fact: it records the administrator's action. Users invited before this task have neither date until their invitation is sent again:
  SGC doesn't know whether their email left, and `invitationSent=false` lists them.
  Two limits: the date says that Keycloak's mail server took the email, not that it arrived; and when Keycloak takes more than 10 seconds to answer,
  SGC counts a failure although the email may leave.*

### E. Web ([ADR-0012](../adr/0012-frontend-react-spa.md), [docs/UI.md](../UI.md))

Every page works on a phone, in light and dark, and with the keyboard alone. Each task has component tests for what isn't trivial.

- [x] **E1 A page loads only its own messages, and the budget** (Phase 0 follow-up). Measure before and after.
  - **Done when:** the landing page's JavaScript no longer grows with other pages' messages, a check refuses a use of `m` other than `m.<key>`,
    and the pull request gives the sizes before and after.

  *Done: the modules keep `m` (project owner, 2026-12-26). This task first said to import every message by name; measured on the whole app,
  that changed nothing. The cause was the bundler: it didn't know that Paraglide's modules have no side effects, so it kept them all in the first file.
  `vite.config.ts` now says so (`moduleSideEffects`), and `m.<key>` or an import by name then give the same sizes.
  The landing page also loaded the message of every error code to show two: it has its own table (`features/session/sign-in-errors.ts`).
  JavaScript, gzip: landing 109.4 KB (was 123.7), dashboard 131.6 KB (was 134.8). `npm run size` fails when the landing page loads another page's message.
  Two findings are in the Follow-ups: the settings page's size, and the shell's error messages.*
- [x] **E2 A title per page, and the tour's focus** (Phase 0 follow-ups). Each route sets its title from a message ("Organisation · SGC").
  The product tour is built on `Modal`: the focus moves into it and stays there, and Escape closes it.
  - **Done when:** a test checks each route's title, and the tour passes `Modal`'s keyboard tests.

  *Done: decisions of the project owner (2026-12-27): Escape counts as "skip the tour", so it's saved and the tour doesn't open by itself again;
  a click outside the tour does nothing, as before, while it closes a `Modal`.
  The TopBar's table gives a page of the shell both its `h1` and its title. The router's own `head` option wasn't used: it adds 1.6 KB and puts
  every page's title in the first file, which E1's check refuses.
  Nothing used `Modal`, which had no tests, so its keyboard tests came with this task. They found that its focus jumped to the close button while a field
  was being typed in, that it opened on that button, that Tab could leave it, that two open modals had the same name, and that its close button
  was always in French. `Dialog` now holds what the tour and `Modal` share. The tour opens on "Next", and a screen reader reads each step.*
- [x] **E3 Navigation.** `permissions.ts` gets the new names. The sidebar shows Organization to everyone, Users with `identity.users.read`, Roles with `access.roles.read`.
  The new routes load on demand, and `check-size.mjs` holds each to the budget of 150 KB.
  - **Done when:** a user with no role sees Dashboard, Organization and Settings, and a forbidden URL typed by hand shows the 403 page.

  *Done: `/organization`, `/users` and `/roles` say that the page is coming, until E5, E8 and E9 write them. Each guarded page checks its permission before it asks
  for any data (`requirePermission`), and shows the same screen when the API refuses. The audit log uses it too, instead of its own message.
  A form loads when its dialog opens (project owner, 2026-12-27): on a prototype of the users page, 136.5 KB instead of 169.4.
  `npm run size` measures the three pages, and fails for a new page that isn't in its list. The audit log and the settings, over the limit, are listed apart.*
- [x] **E4 Shared pieces**, our own code (`CLAUDE.md` rule 7): a tree view (arrow keys, Home and End, `role="tree"`), a picker with a search as you type
  (a user, a position, an org unit), and a date and time field.
  - **Done when:** each has keyboard tests, and the pickers show loading, empty and error states.

  *Done: `TreeView`, `Picker` with `UserPicker`, `PositionPicker` and `OrgUnitPicker`, and `DateTimeField`, with no package. No page uses them before E5.
  - **The tree** starts open. The arrows move and Enter selects, so that going through it doesn't load each unit.
  - **A picker chooses nothing by itself:** Enter does nothing until the arrows reach an option, and a text left without a choice goes away.
    Its list opens in the page's flow, under the field: over the page, a dialog that scrolls would cut it off. A user is searched from 2 letters (D6),
    a position by the API too, and a unit in the browser, which has the whole tree.
  - **The date field is our own** (project owner, 2026-12-27). The browser's own field follows the browser's language, not SGC's: in an English browser,
    a French or Creole page would ask for the month before the day. The user types the date as SGC's language writes it, `jj/mm/aaaa` in French and Creole,
    and the time, or opens a calendar (`Calendar`) with the mouse or the keyboard. The date shows again below in words, with the time zone.
    The months and days are messages: most browsers have none in Creole.
  - **A day without a time starts at midnight,** as a file's days do (B8). A half-typed date is an error: the API reads an empty one as "now" or "no end".

  The keys, the states and the half-typed dates were also checked in Chromium, set to English for the dates, and the look at 320 px in the dark theme.*
- [x] **E5 The organization page.** The tree, and for the selected unit its positions with their holders, a *vacant* mark and the head.
  Create, rename, move and archive a unit. On a phone the tree becomes a drill-down.
  - An action shows only where `GET /units` allows it. The empty state leads to the import.
  - **Done when:** steps 3 and 6 of the exit demo work by hand.

  *Done in two pull requests (project owner, 2026-12-27). The first, the page that reads the chart:
  - **From 1024 px, the tree and the unit side by side,** each scrolling on its own. The tree gives each unit's count of vacant positions, its own only.
    On a smaller screen, one unit at a time, with links to its sub-units and to the units above it.
  - **The address keeps the unit** (`/organization?unit=…`): Back returns to the one before, and a link can be shared. The link of an archived unit,
    which the tree leaves out, still shows it, with a mark.
  - **An empty chart** leads whoever can import to `/organization/import`, which says that it's coming until E7, and tells the others that an administrator fills it.
  - **On a phone, the shell was wider than the screen,** by 12 to 33 px at 320: the end of each page was cut off. Fixed here for every page.
  - The demo bank was imported through the API into a stack made for the check: 12 units, 30 positions, all vacant, then an acting holder and a deactivated one.

  The second, the four actions, each in a dialog that loads when it opens:
  - **An action shows only where the API allows it.** Moving also needs the permission on the unit's parent and on another place to go, so the button is missing
    from a unit that can go nowhere else. The list of new parents holds only the places allowed, the top level among them.
  - **What only the API knows, it says itself:** a code already taken and a chart deeper than 20 levels show next to their field,
    and a unit that still has sub-units or positions says so when the user archives it. After any refusal, the chart loads again.
  - **A new unit shows once it's created, and the parent of an archived one.** An empty chart also offers to create the first unit.
  - **Fixed in E4's fields:** with the picker's list or the calendar open, a click on a button below missed it, because the list closed under the mouse.
  - Checked on a stack made for it, with the demo's role on the position "Directrice d'agence, Pétion-Ville" (step 4): its holder can change Pétion-Ville
    and its sub-units, sees no action in Cap-Haïtien, and the API answers 403 to the same requests. Two parts of the demo's steps come later:
    the import's screen (step 3, E7) and adding a position (step 6, E6).*
- [x] **E6 Positions and assignments.** Create, change and archive a position, choose the position it reports to and the unit's head.
  Assign a user (kind, start, replace the primary assignment) and end an assignment.
  - The assign dialog says that a holder gets the roles assigned to the position.
  - **Done when:** each 409 of B3 and B4 shows its own message, and step 7 of the exit demo works by hand.

  *In two pull requests (project owner, 2026-12-27): the positions, then the assignments. The first:
  - **Each position has a page,** in its unit's place: its unit, the position it reports to, its holders with their dates (the past ones on demand),
    and the active positions that report to it. Archiving is refused while there are some, and until now nothing said which:
    `GET /positions/{id}` gives them, each with its unit.
  - **The address keeps the position** (`/organization?unit=…&position=…`), so that Back works and other pages can link to one.
    The position alone is enough: the page finds its unit, and also corrects a link made before the position moved.
  - **Add, edit and archive a position, and choose the unit's head** among its positions, or none. Editing moves it to another unit too,
    among those where the user has the permission. The form says beforehand that a head who leaves its unit stops being its head.
  - **Each 409 of B3 shows its own message,** next to its field when it's about one.
  - Checked on a stack made for it: the refusals above, step 6 with the role on Pétion-Ville (its holder adds a position there, sees no action in Cap-Haïtien,
    and the API answers 403 to the same requests), and a role revoked while a dialog was open.

  *The second:
  - **Assign someone to a position:** the person, primary or acting, a start (now when it's left empty) and, if it's known, an end.
    The dialog says that they get the position's roles, and names those roles to whoever may read them.
  - **A person who already has a primary assignment:** the dialog names it, with its dates, and offers to end it when the new one starts.
    The user has to agree, and agrees to end that one: with another person or other dates, the dialog asks again if it's another. Where the user may not end it,
    or where no replacement is possible, the dialog says what to do instead. The API says which assignments are current: the browser's clock may be wrong.
  - **End an assignment,** now or on a date, which can only be moved earlier. One that hasn't started yet is withdrawn.
  - **Each 409 of B4 shows its own message,** next to its field when it's about one. After a refusal the position loads again.
  - **Changing assignments loads the signed-in user's permissions again:** they may be the one who gets the position's roles, or loses them.
  - Checked on a stack made for it: step 7 as written, with Marie and Jean invited by email (through the API: E8 has the screen). Jean, assigned to the position,
    adds one in Pétion-Ville; Marie's next save there gets 403; the role assignment hasn't changed. Also the refusals of B4 that the page can meet, a primary assignment replaced,
    one that someone else must end, and a planned end.*
- [x] **E7 The import wizard.** Three steps: the files, with a template to download for each; the dry run's report, with counts by file and a table of errors
  (file, line, column, message); the result.
  - With a people file, it asks Identity's dry run too (D7), and says how many invitations will go out before the confirmation.
    On confirmation it invites first, then commits the org chart (B8). A commit invites at most 100 people: the wizard sends the file again
    while `toInvite` and `invited` aren't 0, and shows the progress. An answer that never came (a proxy's timeout) is a commit to send again too.
    Both dry runs check the addresses: the wizard shows such an error once.
  - **Done when:** each import error code has a message in fr, ht and en, and steps 2, 3 and 8 of the exit demo work by hand.

  *Done:
  - **The files.** Each has a button in SGC's language, the browser's own control being in the browser's, and what each of its columns holds.
    Its template is the header line alone: an example line could be imported by mistake, or send an invitation. It has a semicolon where the browser's
    language writes decimals with a comma, as Excel expects there, and a comma elsewhere. A file over 2 MiB is refused before anything is sent.
  - **The check** copies the files, and the import sends those copies: a file saved again in between changes nothing.
    One that changed between its choice and the check has to be chosen again.
  - **The report** counts by file, or not at all when a file can't be read, since no line is checked then. It shows the errors by file, line and column, 100 at a time:
    a report with 15,000 shows in about a tenth of a second, so the server needs no cap. A cell in the wrong format says what to write there (a date, a kind, a yes or no),
    and `primary_exists` no longer offers to replace anything.
  - **The import** shows how many invitations have gone out. A group whose answer is lost is sent again, three times at most. When someone can't be invited,
    or when an answer never comes, it stops and says so. Checking the files again then shows what is left to do, or that everything was saved.
    Leaving the page meanwhile asks first, and stops it before its next request.
  - **Someone who may import but not invite** can import people who all have an account. Otherwise the report says how many have none, and offers no import.
  - **The organization page has a link to the import,** next to the chart too: step 8 needs one once the chart is no longer empty.
  - Checked on a stack made for it: steps 2, 3 and 8 as written, with 6 emails in Mailpit; an answer lost on the way, without a second email to anyone;
    130 people in two groups, with Keycloak stopped during the first; errors that both dry runs find; the same files again, which change nothing.*
- [x] **E8 Users.** The list (status, search, and the invitations whose email hasn't left: D9). The invite dialog, with an optional position:
  it then starts the assignment, and says so if that second step fails.
  A user's page: status, positions, role assignments, send the invitation again, deactivate and reactivate.
  - The deactivation's confirmation lists the positions the user holds.
  - An invited user shows their invitation's state (D9): "sent" with its date, never "received"; without that date, "on its way" for the 10 minutes that follow
    the request, then "the email didn't leave", next to the button that sends it again. Without the request's date (invited before D9),
    SGC doesn't know, and the page says neither.
  - **Done when:** steps 5 and 9 of the exit demo work by hand, and so does the deactivation of step 10. Its revoke is E10's (project owner, 2026-12-28).

  *Done in two pull requests (project owner, 2026-12-28): the pages that read, then the actions. The first:
  - **The list** gives each user's status and current positions, 50 at a time, with a search and one filter: active, invited, deactivated,
    or the invitations whose email hasn't left. It's a list of rows rather than a table, so nothing scrolls sideways on a phone.
    The address keeps the search and the filter (`/users?search=…&show=…`): Back, from a user's page, returns to the same list at the same place.
  - **A user's page** (`/users/{id}`): their last sign-in, their invitation, their positions with the dates (the past ones on demand), each linked to the org chart,
    and their roles for whoever may read them.
  - **The roles their positions give show too,** each with what gives it, a position or the user's own assignment, and where it counts (project owner, 2026-12-28).
    With the user's own alone, the page would say that a branch manager has no role.
  - **The API says where an invitation's email stands:** `invitation.state` is `sent`, `sending`, `notSent` or `unknown`, by the server's clock,
    since a browser's may be wrong (project owner, 2026-12-28). The page asks again every 5 seconds while an email is on its way.
  - Checked on a stack made for it: the demo's 6 people imported, one with a role through their position; an invitation asked for with the mail server stopped,
    which the page followed until its email left; one past the 10 minutes; 140 users in three pages; and an Auditor, who reads both pages.

  *The second:
  - **The invite dialog** asks for the address, the names and the language, the organization's unless another is chosen. Someone who may assign positions
    can give one too, held from now on as the primary assignment. Their page opens afterwards, and shows where the email stands.
  - **The position is checked before the email goes out.** One that was archived, or that the administrator can't assign, is refused and nobody is invited.
    When the invitation goes out and the position still fails, the dialog says so and keeps the position alone, to try again or to choose another.
  - **Send again** is on the user's page, and on each row of the list whose email didn't leave. Several at once wait for the pilot (Follow-ups).
    It does nothing while an email is on its way, or the person would get two. The list now follows such an email too, every 5 seconds.
  - **Deactivate** lists the positions that the person keeps. For someone who never signed in, it says that their invitation is withdrawn.
    One's own page has the button too: the API refuses, and its message says why.
  - Checked on a stack made for it: steps 5 and 9, whose text now says where an ended session leads, and the deactivation of step 10. Also a position archived while the dialog was open,
    one that failed after the invitation and was given at the second try, with a single email; an invitation withdrawn, whose link stops working,
    then reactivated, whose same link works; and an email sent again from the list after the mail server was down.*
- [x] **E9 Roles.** The list and the editor. Permissions are grouped by module, each with a label, one line of description and its reach.
  EveryUser permissions aren't offered. Tenant Admin is read-only, with a sentence that says why.
  - A permission's label and description are web messages, keyed by its name (§1).
  - **Done when:** a permission without a label in the three languages fails `typecheck` or a test, and not a user.

  *In two pull requests (project owner, 2026-12-28): the pages that read, then the actions. The first:
  - **The list** gives each role's description and how many permissions it gives. The administrator role gives all of them, so it says that instead of a number.
  - **A role's page** (`/roles/{id}`) shows its permissions by module, each with its label, a line of description, and "By unit" or "The whole organization",
    which a sentence explains. A role that gives nothing says so, as four of the default roles do until Phase 2. E10 adds who holds the role.
    The roles on a user's page lead there.
  - **The labels** are web messages, checked by two tests. `PermissionMessagesTests` compares the message files with the modules' real catalog, both ways,
    and a web test compares the page's table with the message files. A permission that an open page doesn't know yet, after an update, shows under its own name.
  - **Managing roles and assigning them** each say that they amount to being an administrator (§6).
  - Checked on a stack made for it: the default roles and one of the bank's, read by an administrator in French and by an Auditor in Creole, against what the API answers.

  The second, the actions. The first four are the project owner's decisions (2026-12-28):
  - **A role is created and changed in a dialog,** opened from the list and from its page: a page of its own would load the form up front and pass the 150 KB.
    A new role's page then opens.
  - **A permission that needs another to be of use** gets a note under it while the other isn't ticked: managing users without seeing them, managing or assigning roles
    without seeing them, and verifying the audit log without reading it. Nothing is blocked nor ticked for the administrator.
  - **The administrator role** keeps its permissions, and its name and description can still be changed, as the API allows (C2).
  - **Two administrators who change the same role:** the API refuses the second save (409 `access.role.concurrent_change`), instead of losing the first one's change.
    Each answer gives the role's `version` (Postgres's `xmin`), and a change gives back the one it started from. A field of the request, not `ETag` and `If-Match`:
    the web app's client only passes on an answer's body. The same request sent again after a lost answer still succeeds, since it changes nothing.
    A deletion takes no version.
  - **Deleting** asks first, and says that only a role that was never assigned can be deleted. The API's refusal shows in the dialog.
  - **A user who changes a role they hold** sees their menu and buttons follow at once. The shell now runs its pages' guards again whenever what the user may do changes,
    whoever changed it: a page they may no longer open says so.
  - Checked on a stack made for it: "Responsable d'agence" of step 4 of the exit demo; two administrators on the same role, whose changes both stay in the end;
    an administrator who takes permissions from the role they hold, down to seeing the roles; the administrator role renamed; a role deleted,
    and one refused because it had been assigned, even once revoked. The audit log has each accepted change once, and none of the refused ones.*
- [x] **E10 Role assignments.** On a role, a user and a position: the assign dialog and revoke.
  The dialog takes a user or a position, the tenant or a unit with or without its sub-units, and the dates.
  - On a unit scope, it names the role's Tenant-reach permissions that will give nothing there (C4).
  - Changing or removing an assignment's end too, as the API allows (project owner, 2026-12-29): without it, a role given until a date is extended
    by revoking it and giving it again.
  - **Done when:** the last-admin refusal shows its message, and step 4 of the exit demo works by hand, and so does the revoke of step 10.

  *In two pull requests: the pages that read, then the actions. Decisions of the project owner (2026-12-29) for the second: nothing is chosen at first
  for where the role counts, so that nobody gives it on the whole organization by accident; from a position, "one unit" suggests the position's own,
  with its sub-units; and the administrator role isn't offered on a unit, with a sentence that says why. The first:
  - **A role's page says who has it:** the people and the positions, those that will have it later too, each with where the role counts and its dates,
    50 at a time, the latest first. The past ones show on demand. A position shows as itself, with its unit and a link to its holders, and not their names
    (project owner, 2026-12-29). A deactivated person and an archived position say so, since they keep the role.
  - **A position's panel lists its roles,** for whoever may read them. An archived position's don't show: nobody holds it.
  - **On a unit, each list names the role's permissions that give nothing there** (ADR-0028), a user's page included. All four of the Auditor's are such.
  - **The API** tells the assignments that have ended from the others (`GET /role-assignments?ended=`), and says each position's unit
    and whether the person is deactivated or the position archived.
  - **Room on the pages:** the confirmations of a user's page and of a role's now load when they open, and the dates no longer bring the date field's code.
    A user's page went from 149 to 148 KB, its new texts included.
  - Checked on a stack made for it: a role given to 57 people and positions, read by an administrator and by an Auditor; one revoked, one withdrawn before it started;
    someone deactivated from their page, and a position archived, which the role's page then says.

  *The second:
  - **One dialog gives a role,** from the role's page (to a position or a person), or from a position's or a person's (which role).
    It proposes a position first, since a position keeps its roles when its holder changes (ADR-0007).
  - **Before the role is given on a unit,** the dialog names its permissions that will give nothing there. It doesn't block (ADR-0028).
  - **Each assignment that hasn't ended has two buttons:** change its end, or remove it, and revoke. Both dialogs show who, which role, where and when.
    On a person's page, a role that comes from their position has none: it's changed on the position, for everyone who holds it.
  - **A refusal shows next to the field it's about,** or under the fields: the last administrator, or the same role given twice.
  - **A user who gives up a right of their own** sees the menu follow at once, and "access denied" on a page they may no longer open.
  - **Room on the pages:** a user's roles load on demand, for whoever may read them. The page itself is at 144 KB, and a role's page at 149 KB.
  - Checked on a stack made for it: step 4 of the exit demo; a role given until a date, extended, left without an end, then revoked, with what the person may do
    following at once; step 10's revoke, and an end, both refused to the last administrator; the administrator role given to someone else, then given up.
    The audit log has each accepted change once, and none of the refused ones.*
- [x] **E11 The audit log names the new actions.** `actionLabels` covers §3's actions, and the detail view shows their before and after.
  - **Done when:** no action raised by this phase shows as a code.

  *Done (the project owner's decisions, 2027-01-01):
  - **Each entry says what happened in its row,** with nothing to open: only what changed, before → after, a role's permissions as added and removed,
    and an import's counts, with its files' fingerprints folded away. Ids stay out. An action that the page doesn't know, from a newer server, shows its code and its data.
  - **On a narrow screen each entry is a block** with its titles, instead of a table that scrolls sideways. A screen reader still gets a table.
  - **The names are checked from both sides.** `AuditActionMessagesTests` compares the modules' real audited events with the three message files, both ways,
    and a web test compares those with `actionLabels`. An action without a name fails the build.
  - **Room on the pages:** the details load after the audit log's page, which is at 149 KB. A role's buttons now load on demand too, for whoever may manage roles.
  - Checked on a stack made for it: the 24 actions raised for real, 109 entries on three pages, read in the three languages without a code or an id, and the chain intact.*
- [ ] **E12 (stretch) The explainer.** From a user's page: choose a permission and a unit, and read which role assignments give it (C8).

### F. Quality gates, CI and docs

- [ ] **F1 The guardrails cover the new modules.** Module boundaries, the RLS coverage of every `tenant_id` table,
  endpoint authorization (a permission on every endpoint), audit facts handled, and error codes with their messages. Extend any list that is written by hand.
  - **Done when:** each guardrail fails when a deliberate fault is put in a new module, checked once and noted in the pull request.
- [ ] **F2 The exit demo in a browser.** `web/e2e/phase-1.spec.ts` plays steps 1 to 11 against the AppHost.
  It reads the invitations through Mailpit's API and completes Keycloak's set-up page.
  Phase 0's spec stays and passes with the new accounts. CI's Exit demo job runs both.
  - **Done when:** it passes in CI on a new runner. It can also run twice on one stack: it invites new addresses each time and accepts an import that changes nothing.
- [ ] **F3 Dependabot for the pins** (Phase 0 follow-up). `.github/dependabot.yml` covers `github-actions` and `docker`, weekly. NuGet and npm stay pinned by hand.
  - **Done when:** Dependabot opens its first pull requests, and `ci` runs on them.
- [ ] **F4 Docs.** The README's development accounts (what each can do, `outsider@demo.test`, the demo files, invitations in Mailpit),
  `CLAUDE.md` (the layout and the commands that changed), `.claude/rules/backend.md` and `web.md`, and `docs/phases/README.md`.
  - **Done when:** a new clone runs the exit demo by hand from the README alone.

## 5. Definition of done

- [ ] The exit demo (§1) runs from a fresh clone following only the README, and as `web/e2e/phase-1.spec.ts` in CI.
- [ ] `dotnet build -warnaserror`, `dotnet format --verify-no-changes` and `dotnet test` pass. Web check, typecheck, test, build, size and licenses pass. CI is green.
- [ ] Every endpoint has a permission, and every permission a reach. `TemporaryPermissionResolver`, the `PHASE-1` markers and the `sgc-admin` realm role are gone.
- [ ] The tenant isolation and RLS coverage tests cover every new table. Each new resource has its cross-tenant 404 test.
- [ ] Every action in §3's table is audited and has a label in the audit log.
- [ ] Every new string exists in FR, HT and EN, the realm's email texts included. Each pull request listed its drafted Haitian Creole.
- [ ] Each new package is justified in its pull request and passes the license gate. One is expected: `Microsoft.Extensions.Caching.Hybrid`.
- [ ] No secret is in the repo. The `sgc-admin-api` client's secret is generated, like the `sgc-web` one.
- [ ] `docs/phases/README.md` marks Phase 1 *Done*. The Follow-ups below are triaged into the Phase 2 spec.

## 6. Risks and mitigations

| Risk | Mitigation |
| --- | --- |
| The cache serves rights that a change elsewhere just removed (another module, another instance) | Each module bumps its counter in the transaction of its change, and each request reads both (B6, C4, C5). Tests for a move, an ended assignment and a revoked role |
| An assignment ends by its date, and no write tells the cache | The cache keeps the dates and each check compares them with the clock. Test under a fake clock (C5) |
| Whoever manages a position's assignments gives its roles, even a role at Tenant scope | The permission is checked on the position's unit (C6). The dialog says what a holder gets (E6). Every assignment is audited |
| `access.roles.manage` and `access.assignments.manage` amount to Tenant Admin | Both are Tenant reach and in no template but Tenant Admin. The role editor's description says so (E9) |
| After C7 and D4 nobody can sign in on a development machine | The seeders create the users and the administrator's assignment (D1, C7). A test signs in on an empty database. The README says how to reset the volumes |
| A Keycloak upgrade changes the Admin API again, as 26.8 did with the audience check | Contract tests against the pinned image (D2). The version changes only in a pull request that runs them |
| Inviting several hundred people is slow or stops halfway: one Keycloak call each | The dry run comes first, and a commit can be sent again (D7). 500 people take 20 seconds on a developer's machine: measure on the pilot's Keycloak |
| A large import raises thousands of audit facts at once | 5,000 rows per file at most (B7). Measure the audit log catching up; if it lags, an ADR decides on a batched fact |
| A CSV saved by Excel in French: semicolons, Windows-1252 | The reader finds the separator. A file that isn't UTF-8 is refused with the fix in the message. Templates to download (B7, E7) |
| The dashboard's JavaScript is at 129 KB of 150 KB, and grows with the shell. The organization and a role's page are at 149 KB, the import at 148 KB, and the audit log at 147 KB (2027-01-01) | New pages load on demand, each under the budget, a form with its dialog (E3), a confirmation too where the page is near its limit, and a part that only some users see (E10), and the API's error messages after the page (Follow-ups) |
| Unreviewed Haitian Creole, in the first email an invitee reads | Each pull request lists it. Open question 2 |
| Scope creep into documents, groups and notifications | The Out list in §2. Ideas go to Follow-ups |

## 7. Open questions

1. **The product's name.** Nothing is decided, and `Sgc` stays in code for the whole phase.
   Decide before the Phase 2 spec ([vision §14](../vision.md#14-open-questions), question 2), since a rename gets dearer with each module.
2. **Who reviews the Haitian Creole?** ([vision §14](../vision.md#14-open-questions), question 5.)
   This phase adds the invitation email, which a new user reads before anything else, and some 200 strings (an estimate).
3. **No ADR is waiting.** ADR-0027 and ADR-0028 cover the phase's two decisions.

## 8. Follow-ups

Items discovered during Phase 1 that belong to later phases.

- **The SaaS realm's ADR (before Phase 5): deactivation in a realm that several tenants share.** Deactivating a user disables their Keycloak account (D5),
  and signing out or refusing them ends its sessions (D4). If one realm serves several tenants and a person is a user of two, one tenant's deactivation
  locks them out of the other. A realm per tenant doesn't have the problem, and neither does an on-premise installation. With a shared realm,
  the handler would disable an account only when no other tenant has an active or invited user on it (found with D5).
- **Decide: a session that outlives a deactivation.** A session ends at the user's next request (D5). A browser that sends nothing between
  the deactivation and the reactivation keeps its cookie, which works again until it expires (12 hours at most after its sign-in). To end every earlier
  session for good, such as after a stolen computer, the user would keep the instant of their last deactivation, and the validation would refuse
  a session that started before it (found with D5).
- **Measure with Phase 1's load: the reads of the user's status.** Each request with a session reads it twice by primary key, for the session (D5)
  and in Access's resolver (C5), and so does each of the SPA's files a signed-in browser asks for, once. If it shows, share one read per request
  (found with D5).
- **Before the pilot, refused sign-ins in the audit log?** A sign-in SGC refuses (`identity.user.not_invited`, `identity.user.deactivated`, D4) is logged,
  with the account's subject or the user's id, and not audited, as D3 did for deactivated users and §3 lists. ADR-0014 counts sign-in among the security
  events, and a regulated customer may expect failed attempts in the trail. An entry for an account the tenant doesn't have has no user to name,
  and anyone with an account at the provider could fill the log: the owner decides, with a limit if it's audited (found with D4).

- **V2, periodic review: who is notified when the owner position has several holders.** A position can have several holders at once (§1),
  and [vision §8.4](../vision.md#84-periodic-review) says "the owner position's holder is notified". Decide with the review cycles
  whether that means every current holder or the primary ones only (found with A3).
- **Fix: regular expressions that end with `$` accept a final line break.** In .NET, `$` also matches before a final `\n`, so `"#1d4ed8\n"`
  passes `AccentColorRule.IsWellFormed`: `PUT /api/v1/tenant/branding` then fails with a 500 when the 8 characters reach the `varchar(7)` column,
  instead of a 400. The same pattern is in `Tenant`'s slug, `ListAuditEntries`' instant and cursor, `Error.IsValidCode`, the permission names,
  the schema names and the API group names. Anchor them with `\z`, as `OrgTextRules.IsValidCode` does, in a `fix/` branch (found with B2).
- **Done (2026-12-27): a maximum depth for the org tree.** Nothing limited it, and the GiST index on `org_units.path` fails with `stack depth limit exceeded`
  from about 55 levels (32-character labels, Postgres 18): creating, moving or importing a unit that deep was a 500. The project owner set the limit at
  20 levels, the top one included (`OrgUnit.MaxDepth`): past it, a create and a move get 409 `organization.unit.too_deep`. A move counts the unit's whole
  subtree, archived units included, since they move with it. The import's dry run reports the same code on the row of each unit that would be too deep,
  or on the closest row above it when the file leaves the unit out (found with B2 and B7).
- **Done (2026-12-14): request properties that are required.** A body that left out a nullable property bound it as `null`, so `{}` moved a unit
  to the top or cleared a head. The owner decided that a missing required property is a 400: `.WithRequestValidation()` now gives it
  `validation.required`, with the other fields' errors, for the members the OpenAPI document lists as required (`.claude/rules/backend.md`;
  found with B3).
- **Decide with the first nested request body: its required members.** `.WithRequestValidation()` checks only a body's top-level members,
  and no request has a nested object yet. In one, a missing nullable member would still read as `null`, and a missing id as the empty id,
  though the document lists them as required. Extend the check to nested objects, or keep their rules in the validator (found with the fix above).
- **Decide when a tenant is large enough: an index for the searches.** `GET /positions` finds a part of a title or a code with
  `unaccent(…) ILIKE '%…%'`, which no B-tree serves: Postgres reads the tenant's positions in title order (`ix_positions_tenant_id_title_id`)
  and stops once the page is full. The users list and the lookup search the same way (D6): with 10,000 users, reading them all takes Postgres about 15 ms.
  That's fine at the target size (ADR-0002). Past that, a trigram index (`pg_trgm`, already installed) on an
  immutable wrapper of `unaccent` would serve it, as a migration of its own (found with B5 and D6).
- **Done (2026-12-27): room for the lists.** An empty page of the shell loaded 134 to 136 KB of JavaScript, of 150, and a list with TanStack Table
  brought the users page's prototype to 151.9 KB (E3). About 9 KB of each page were the messages of every API error code, which grow with each phase.
  The owner decided to take them out of the pages before E5. They stay in one table, which the API client loads before it reports an error,
  and the shell once it shows: a form isn't lost to the reload that a missing file causes after a deployment. An empty page now loads 125 to 127 KB,
  and the audit log 143.4 KB (was 152.2), so `npm run size` measures it too (found with E1 and E3).
- **Fix: small gray text below 4.5:1 (WCAG 2.2, 1.4.3).** In the dark theme, `text-muted` reaches 4.42 on `surf2`, and `text-subtle` 4.48 on `surf` and 4.10 on `surf2`.
  In the light theme, `text-subtle` reaches 4.43 on `surf2` and 4.24 on the page's background. The audit log's column titles are among them.
  Change the three values in `styles.css`, with a test like the accent's, in a `fix/` branch (found with E4).
- **Done (2026-12-27): English dates.** The project owner decided that English puts the day first too, so that the same numbers are the same date for everyone
  in an organization: 12/01/2027 is January 12 in the three languages, in the date field and in the audit log. `lib/format.ts` uses British English (`en-GB`),
  which also writes the time in 24 hours. A time typed as "8:30 PM" still works (found with E4).
- **After E9: the tour's steps for the new pages.** The tour shows the dashboard, the audit log and the settings. The organization, the users and the roles
  get theirs together, once the three pages are there (project owner, 2026-12-27; found with E3).
- **Three forms send nothing when tried again as they are, after the API refused a field.** TanStack Form keeps that refusal until the field changes:
  moving a unit (its parent), a position's superior, and the organization's settings. If the cause was elsewhere (a tree too deep, until a colleague
  moves another unit), the button does nothing. The invite dialog clears the refusal first (E8), and they could too (found with E8).
- **Decide: run the message checks for a change to the messages alone.** `ErrorMessagesTests`, `PermissionMessagesTests` and `AuditActionMessagesTests` are .NET tests,
  and CI skips those for a pull request that touches only `web/`. One that removes the texts of an error, a permission or an audited action there would pass,
  and fail on the next backend change.
  Adding `web/messages/` to the backend job's paths closes it, at the cost of that job for each pull request that changes a text (found with E9 and E11).
- **Decide: tell a screen reader that the page changed.** Each page has its title (E2), but a browser announces a title only when it loads a page,
  and the router changes pages without loading. The focus stays on the link in the nav. Moving it to the new page's `h1`,
  or announcing the title in a live region, would say it (found with E2).
- **Done (2027-01-01): the audit log's filter.** A large import adds an entry for each change it makes, so a decision of the week before could be hundreds of entries down.
  The page now keeps one action, or all those of an area (organization, users, roles, settings), from one day to another, both included, in the user's time zone.
  `GET /audit/entries` did it already. The address holds the filter, so it can be kept or sent to a colleague.
  The table is plain JSX instead of TanStack Table, whose package is gone (ADR-0031), which made the room: the page is at 147 KB with its filter (was 148.7 without).
  The import's "leave?" dialog now loads just after its page, which is at 148 KB (was 149.7) (project owner; found with E11).
- **Measure: the audit log catching up after a large import.** A commit of two 5,000-row files raises thousands of facts at once (§6).
  B7 doesn't measure how long the audit log takes to append them; do it with the demo files (B8), and if it lags, an ADR decides on a batched fact (found with B7).
- **Decide: an import that moves people.** B8's import never ends or replaces an assignment: a primary line for a user who holds another primary
  is `primary_exists`, and the administrator ends the old one by hand first. A turnover by file would need a `replace_primary` column, or an end
  date, and the rules of what a line ends (found with B8).
- **Decide: the image's ICU.** The `-chiseled-extra` image (B8) adds about 57 MB, mostly ICU, which .NET doesn't load while globalization stays
  invariant; the time zones' data is about 4 MB. If its size matters before a feature formats for a language, copy only `/usr/share/zoneinfo`
  from the build stage into the plain chiseled image, and keep the startup check (found with B8).
- **Fix: a NUL in a query string is a 500.** Postgres refuses a NUL in a text parameter, so `GET /api/v1/audit/entries?action=%00` fails
  with a 500 instead of a 400: `ListAuditEntries`' validator checks the action's length only. B5's lists refuse control characters in their
  search and cursor (`validation.format`); do the same for the audit log's action filter, in a `fix/` branch (found with B5).
- **Decide with the first permission removed or renamed: the roles that store it.** A role stores its permissions' names (C2), and nothing
  checks them against the catalog once stored. A release that drops or renames one leaves the old name in the roles that hold it: `GET /roles`
  lists it, and a `PUT` that sends back what it read gets 400 `access.role.permission_unknown`. A migration of the roles' data, or C3's step,
  would rename or remove it (found with C2).
- **Decide with the first real tenant creation: who runs the default roles' step.** Only Access's development seeder runs it (C3), for the demo tenant
  at each start. A tenant created for real (the SaaS control plane, an on-premise installation) needs it run at its creation, and every tenant needs it
  after a release whose templates changed: a step per tenant at startup, or a job. Until then a production tenant has no Tenant Admin.
  An ADR (`/adr`) records the choice, and answers ADR-0028's follow-up on how an upgrade adds a release's new permissions (found with C3).
- **E12: the top level in the explainer.** `unitId` names a unit, so `GET /explain` can't ask an OrgUnit permission on the tenant's top level,
  where only Tenant scope gives it (C6: creating a top-level unit). `EffectiveAssignments.Explain` already answers it (`tenantScopeRequired`).
  If E12's screen needs it, the request gets a way to name the top level (found with C8).
- **Decide: required query parameters in the API document.** A list's or the explainer's query parameters bind as nullable, so that a missing one
  gets the validator's `validation.required` rather than a bare 400, and the document lists them all as optional: the generated client lets a caller
  leave out `GET /explain`'s `userId` and `permission`. A transformer could mark the ones a validator requires, or the client lives with it (found with C8).
- **Decide before the pilot: Keycloak's pages and its "forgot password" email in Creole.** A user whose language is `ht` gets the invitation in Creole (D8),
  then reads the pages it leads to, the sign-in page and the "forgot password" email in French. Keycloak has no Haitian Creole. Three ways to add it:
  - texts in the realm file, as D8's: about 30, plus the error messages, and nothing to install. Keycloak would still write the lifetimes in French
    outside a text that does as D8's;
  - a theme with a file of messages per language, which each installation adds to its Keycloak. It fixes the lifetimes, and Phase 5's theme needs one anyway;
  - giving the translation to Keycloak itself, which asks for two people to maintain a language. Every installation would then have it, after an upgrade.

  ADR-0027 leaves these pages to the theme, and has Phase 4's spec decide whether the pilot needs it. Whoever reviews the Creole (§7) reviews these texts too (found with D8).
- **Decide: a limit on sending an invitation again.** Nothing limits how often an administrator resends an invitation (D3), and each sends
  an email through the realm's SMTP server. A cooldown per user, or a rate limit (a 429, whose messages `ErrorMessagesTests` would then require),
  would bound it (found with D3).
- **Before the pilot: sending several invitations again at once.** After an outage of the mail server, `GET /users?invitationSent=false` lists whom it concerns
  (D9), but each invitation is sent again on its own. The page could send one request per person listed, or an endpoint takes them all.
  The project owner left it out of E8 (2026-12-28), to decide with the pace of the customer's mail server (below): hundreds of emails at once
  could meet the limit that stopped them the first time. It meets the limit above too: each one sends an email (found with D9).
- **Decide: an account that stays disabled after a reactivation.** When Keycloak refuses to enable it, or stays unreachable past Wolverine's retries,
  the message goes to the dead letters and the administrator sees nothing: the user is active in SGC and can't sign in, until someone deactivates
  and reactivates them again. D9 shows the same failure for the invitations' emails; this one could follow, or the operators get an alert (found with D5).
- **Decide: an administrator deactivated while they invite.** The invitations (D3) and the import (D7) check the administrator's rights when the request
  starts, not again under the users lock as D5's changes of status do: an import under way goes on, for 30 seconds at most (found with D7).
- **Before the pilot: the pace of the customer's mail server.** An import raises one email per person, sent as fast as Keycloak answers. A mail server
  that takes only so many a minute refuses the rest: each is tried again for about 6 minutes (the outbox's five retries), then goes to the dead letters.
  D9 shows whom it concerns. If the pilot's server has such a limit, the handler slows down, or its retries last longer (found with D7).
- **Phase 5's deployment guides: the search text in a proxy's logs.** `GET /users?search=` and `GET /users/lookup?q=` carry a part of a person's name
  or address in the URL, as every `GET` search does. SGC logs no query string and its traces redact them, but a customer's reverse proxy may log whole URLs:
  the guides say how to leave the query strings out (found with D6).
- **Decide with the first deployment on another OpenID Connect provider: the admin client's secret.** Signing in works with any provider (ADR-0006),
  and the admin port then fails every call with an error in the log (D2). But ADR-0027 checks `IdentityProvider:Admin:ClientSecret` at startup,
  so such a deployment must set a secret that serves nothing. The ADR or the adapter for that provider decides whether the check depends on the provider
  (found with D2).
