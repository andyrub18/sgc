# SGC: Product Vision

> **Status:** living document · **Last reviewed:** 2026-12-12
> **Supersedes:** [archive/prototype/overview.md](archive/prototype/overview.md)
>
> This is the source of truth for *what* we build and *why*. Architecture decisions
> (*how*) live in [adr/](adr/README.md). Delivery plans live in [phases/](phases/README.md).

---

## 1. One-liner

**Controlled procedures that people actually follow.**

SGC is a process and compliance hub for regulated mid-size organizations. They write their
procedures (SOPs, policies, forms, process maps), get them approved through their own
hierarchy, push them to the people who must apply them, and can prove all of it to an auditor.
It's trilingual (French, Haitian Creole, English) and runs on-premise or as SaaS.

*SGC* is a working name ("Système de Gestion de Connaissance"). See [Open questions](#14-open-questions).

## 2. The problem

1. **Knowledge walks out the door.** When an employee leaves, how they did the job leaves with
   them. In Haiti and the Caribbean, high turnover and emigration make this worse than average.
2. **Procedures are missing, scattered or stale.** Word files on shared drives and email
   attachments, with no single "current" version and no owner.
3. **Non-standard execution.** Two branches do the same task two different ways. That causes
   errors and inefficiency, and regulators notice.
4. **Onboarding is slow and expensive.** New hires learn by shadowing, and nobody knows what
   they're supposed to have read.
5. **No evidence.** When an auditor, regulator or donor asks who approved this procedure, when
   it took effect, and whether staff were informed, the answer is a week of digging.

Regulated sectors (banks, microfinance, insurance, health, telecoms, NGOs with donor audits,
public agencies) *must* keep controlled procedures anyway. Today they do it badly, by hand.

## 3. Who it's for

**Primary market:** organizations of 50–2,000 employees in regulated sectors, in Haiti and the
French-speaking Caribbean first, then wider French-speaking markets.

| Persona | What they need from SGC |
| --- | --- |
| **Quality / Compliance manager** (buyer, power user) | A single controlled library, workflows that match the org chart, evidence on demand, reminders that run themselves |
| **Author** (process owner, department head) | Write or upload a procedure quickly from a template, submit it, see where it's stuck |
| **Approver** (manager, compliance, legal) | See *what changed*, approve or reject in one click, delegate when away |
| **Employee / Reader** (everyone) | Find the right procedure fast, in their language. Know what they must read. Confirm it in one click |
| **Auditor** (internal or external, read-only) | Version history, approval trail, acknowledgement reports, exportable |
| **Tenant admin** (IT) | SSO/LDAP, org structure import, roles, branding, email settings, backups (on-prem) |

## 4. Positioning

### What we are not

- **Not a general wiki / knowledge base.** Confluence, Notion and SharePoint own that space and we lose there.
- **Not a BPM / process-execution engine.** We don't run business transactions (Camunda, ServiceNow).
- **Not an e-signature platform.** We record approvals with strong audit evidence. Qualified
  electronic signatures are a possible integration later, not a core feature.

### What we are

A **document control system** built around three ideas:

1. **Positions, not people.** Ownership, roles, required reading and approval routing attach to
   *positions* in the org chart. When someone leaves, their replacement takes over the
   position and inherits everything. This is the knowledge-retention pitch built into the data model.
2. **Evidence by default.** Every approval, publication and acknowledgement is recorded in a
   tamper-evident audit log and can be exported for an audit.
3. **Opinionated defaults, flexible configuration.** Industry template packs (Bank, Health, NGO)
   get a tenant running in 15 minutes. Everything is still configurable: branding, structure,
   roles, document types, numbering, workflows, email templates.

### "Why not SharePoint + Power Automate?"

| | SharePoint + Power Automate | SGC |
| --- | --- | --- |
| Unit of work | Files | Procedures with a lifecycle (draft → review → effective → superseded) |
| Approvals | Build-your-own flows, owned by a person | Routed by **position and hierarchy**, with delegation, deadlines and separation of duties |
| Required reading | Not built in | Assigned by position or department, with acknowledgements and reminders |
| Periodic review | Not built in | Review dates, owner reminders, escalation |
| Audit evidence | Scattered logs | Tamper-evident trail, one-click audit export |
| Languages | Interface in FR/EN | Interface **and content** in FR / **HT** / EN |
| Hosting | Microsoft cloud | SaaS **or** on-premise (one application container plus Postgres, and a migration container run once per release) |

### Differentiators

- Haitian Creole as a first-class language. Nobody else offers it.
- On-premise parity for regulators and data residency, plus AI that runs on local models.
- Priced for the region (see [§12](#12-business-model)).
- Industry template packs written with local practitioners.

## 5. Product principles

1. **Positions over people** (see above). People change, positions persist.
2. **Evidence is a side effect, never extra work.** If a user did it in SGC, it's already provable.
3. **The default path takes 15 minutes.** Set up a tenant, import the org chart, invite users, pick a template pack.
4. **Show what changed.** Reviewers and readers see diffs, not whole documents again.
5. **Every string in three languages.** French is the default; Haitian Creole and English are full citizens.
6. **On-prem is not second class.** Every feature works on-premise. External services sit behind adapters ([ADR-0013](adr/0013-ports-and-adapters-for-deployment-parity.md)).
7. **Data never leaves without consent.** AI is pluggable and can run fully local. Tenant data is never used to train anything.
8. **Boring technology, sharp domain.** We spend our innovation budget on the domain model and the UX, not the infrastructure.

## 6. The core value chain

```text
 ┌──────────────┐   ┌───────────────────┐   ┌────────────────────┐   ┌───────────┐
 │  Org model   │──▶│ Documents         │──▶│ Approval workflow  │──▶│  Publish  │
 │ units,       │   │ owned by a        │   │ routed through the │   │ effective │
 │ positions,   │   │ POSITION, typed,  │   │ hierarchy, deadline│   │ date      │
 │ people       │   │ versioned         │   │ delegation, audit  │   │           │
 └──────────────┘   └───────────────────┘   └────────────────────┘   └─────┬─────┘
        ▲                                                                   │
        │           ┌───────────────────┐   ┌────────────────────┐          ▼
        └───────────│ Periodic review   │◀──│ Read & acknowledge │◀── Required reading
                    │ owner reminded,   │   │ by position or     │    assigned by
                    │ new revision      │   │ department, proof  │    position or unit
                    └───────────────────┘   └────────────────────┘
                                   everything ──▶ Audit log ──▶ Reports and exports
```

## 7. Domain glossary

These terms are used the same way in code, UI and docs. Agents and contributors: **use these names**.

| Term | Definition |
| --- | --- |
| **Tenant** | A customer organization. On-premise installs have exactly one. |
| **Org unit** | A node in the org tree (company → division → department → team). Has a type and a code (e.g. `CRD`). Its type is a short label the tenant writes. A tenant may have several top-level units. One of its positions may be its *head* ([ADR-0009](adr/0009-approval-workflow-engine.md)). |
| **Position** | A seat in an org unit (e.g. "Credit Analyst, Branch Pétion-Ville"). **Several users can hold it at once:** a seat isn't one person. May report to another position, in any unit. Exists whether or not someone holds it: with no current holder, it's *vacant*. |
| **Assignment** | A user holding a position, either *primary* or *acting* (interim), from a start to an optional end. **A user has at most one primary assignment at a time,** and any number of acting ones. |
| **User** | A person with a login. Identity comes from the identity provider ([ADR-0006](adr/0006-authentication-keycloak-oidc-bff.md)). Business data stays local. |
| **Group** | An ad-hoc set of users or positions (e.g. "Branch managers", "Fire wardens"). |
| **Permission** | A fixed capability defined in code (e.g. `documents.publish`). Each one declares its *reach* ([ADR-0028](adr/0028-permission-reach-and-built-in-tenant-admin.md)). Tenants can't invent permissions. |
| **Reach** | What a permission's resources belong to, fixed in code ([ADR-0028](adr/0028-permission-reach-and-built-in-tenant-admin.md)). `OrgUnit`: resources that carry an org unit. A role assignment in any scope gives the permission, and each resource is then checked against the scope. `Tenant`: resources that belong to no org unit (branding, the audit log, users, roles). Only a role assignment at tenant scope gives it. `EveryUser`: the caller's own data, or what every user sees. Every active user holds it, and no role does. Not to be confused with a role assignment's *scope*, which the tenant chooses. |
| **Role** | A bundle of permissions. Tenants define their own, starting from *template* copies (Quality Manager, Author, Approver, Reader, Auditor). One role is built in: **Tenant Admin** holds every permission by definition, and can't be edited or deleted ([ADR-0028](adr/0028-permission-reach-and-built-in-tenant-admin.md)). |
| **Role assignment** | Gives a role to a user, position or group, **within a scope:** the tenant, or an org unit with or without its sub-units, from a start to an optional end ([ADR-0007](adr/0007-authorization-scoped-rbac-positions.md), [ADR-0028](adr/0028-permission-reach-and-built-in-tenant-admin.md)). Given to a position, it applies to each of its current holders, primary or acting. On an org unit, the role's `Tenant`-reach permissions give nothing. |
| **Delegation** | A user temporarily handing their approval duties to someone else for a date range. |
| **Document type** | Tenant-configured kind of document (SOP, Policy, Form, Guide, Process map) with custom fields, a numbering pattern, a default workflow and a review period. |
| **Document** | The stable identity of a controlled document: reference code (`SOP-CRD-012`), owner position, folder, type. |
| **Version** | One revision of a document's content. **Status lives here, not on the document** ([ADR-0008](adr/0008-document-lifecycle-and-versioning.md)). |
| **Effective version** | The version currently in force. At most one per document. |
| **Attachment** | A file attached to a version (PDF, Word, Excel, image), such as a blank form to fill in. A new revision carries it forward by reference ([ADR-0008](adr/0008-document-lifecycle-and-versioning.md)). |
| **Document link** | A reference from a version to another document, such as an SOP pointing to the Form it uses. It's part of what gets approved and always opens the target's effective version, so the target can be revised on its own. |
| **Change significance** | *Minor* (editorial: no re-acknowledgement) or *major* (requires approval and re-acknowledgement). |
| **Workflow definition** | A versioned template of approval stages for a document type or org unit ([ADR-0009](adr/0009-approval-workflow-engine.md)). |
| **Workflow instance** | One run of a definition for one version. Locked to the definition version it started with. |
| **Approval task** | One person's (or one position's) required action in a stage. |
| **Reading assignment** | "Holders of these positions or units must read this document" (the rule behind required reading). |
| **Acknowledgement** | A user's recorded confirmation that they read a specific version. |
| **Review cycle** | Recurring obligation for the owner to re-validate a document (e.g. every 12 months). |
| **Audit entry** | An immutable, hash-chained record of a meaningful action ([ADR-0014](adr/0014-tamper-evident-audit-log.md)). |

## 8. Key flows

### 8.1 Document lifecycle (per version)

```text
            submit                 all stages approved        effective date reached
  Draft ───────────▶ In review ──────────────────────▶ Approved ─────────────────────▶ Effective
    ▲                    │                                                                 │
    │ changes requested  │ withdrawn by author                    new version becomes      │
    └────────────────────┘                                        effective                ▼
                                                                                      Superseded
  Document level: Active ⇄ Retired (archived; retention rules apply)
```

- A document can have an **effective version and a draft revision at the same time**. The UI
  shows this as "Under revision", which is *derived* from the versions, not stored.
- **Separation of duties:** by default, an author can't approve their own version (configurable per tenant).

### 8.2 Approval

1. The author submits a version. The system picks the workflow definition (by document type, then org unit, then tenant default).
2. Each stage resolves its approvers from **rules**: the author's manager, N levels up, holders of position X, role Y in the document's unit, or a specific person.
3. Stages run in sequence. Inside a stage, approvals are parallel with a quorum (*all*, *any*, *N of M*).
4. Each task has a deadline. Missing it sends a reminder, then escalates up the hierarchy.
5. Delegations reroute tasks automatically while the delegator is away.
6. Rejecting requires a comment and sends the version back to Draft.
7. Every step goes to the audit log, and every assignment or outcome triggers a notification (in-app and email).

### 8.3 Distribution and acknowledgement

1. When a version becomes effective, its **reading assignments** produce a to-do for every user who currently holds a targeted position or unit.
2. A minor change doesn't trigger re-acknowledgement. A major change does.
3. New hires assigned to a position automatically get that position's required reading. **This is the onboarding feature.**
4. Reminders and overdue reports go to the user and their manager.

### 8.4 Periodic review

At `review_due_date − N days` the owner position's holder is notified. They either confirm "still valid" (recorded, which resets the cycle) or open a new revision.

## 9. What a tenant configures

| Area | Settings |
| --- | --- |
| Branding | Name, logo, accent color, email footer, custom domain (SaaS) |
| Languages | Enabled languages, default language |
| Organization | Org units (tree), positions, reporting lines, assignments. Import from CSV/Excel |
| Access | Roles (permission bundles), role assignments with scope, groups, SSO/LDAP mapping |
| Documents | Document types, custom fields, numbering patterns, folder tree, templates |
| Workflows | Definitions per type or unit, deadlines, escalation, separation-of-duties toggle |
| Compliance | Review periods, acknowledgement rules, retention periods |
| Notifications | Email templates (Liquid), digest frequency, per-user preferences |

## 10. Scope

### MVP (Phases 0–4): sellable to a first pilot customer

- Tenant setup wizard: branding, org chart import, invitations, template pack
- Org units, positions, assignments, roles, scoped role assignments, delegation
- Document types with custom fields and numbering. Folders. Rich-text editor (TipTap). Attachments (PDF, Word, Excel, images)
- Document links: a procedure links to the forms and other documents it uses, and each link opens their current effective version
- Versions with diff, change significance, effective dates
- Approval workflows (stage-based), task inbox, deadlines, reminders, escalation, separation of duties
- Notifications: in-app and email, localized and branded
- Reading assignments, acknowledgements, overdue reminders
- Audit log with export
- Full-text search with filters, respecting permissions
- "My work" home page; Ctrl+K command palette

### V2: enterprise depth

- Process maps (xyflow) linked to SOP steps
- Periodic review cycles and expiry dashboards
- Quizzes and onboarding paths per position
- SAML, LDAP/AD sync, SCIM provisioning
- Retention policies and legal hold
- Compliance dashboards and scheduled reports
- Public REST API and webhooks
- Controlled PDF export with "uncontrolled when printed" watermark
- On-prem packaging (Compose, then Helm), signed license keys

### V3: AI assistance (all permission-aware, all pluggable to local models)

- Hybrid semantic search (keyword + vector)
- "Ask the procedures": Q&A with citations, restricted to what the user may read
- Draft an SOP from bullet points or from an uploaded Word document
- FR ↔ HT ↔ EN translation drafts (flagged for human review)
- Detect duplicate or contradicting procedures
- Generate quizzes from an SOP

### Explicit non-goals (for now)

Real-time co-editing · native mobile apps (responsive web instead) · running business processes
as transactions · regulated e-signatures (21 CFR Part 11 / eIDAS qualified) · general file sharing.

## 11. UX principles and key screens

- **Home = "My work":** approvals waiting, documents to read, reviews due, my drafts and where they're stuck.
- **Approve from a diff** against the effective version, with comments anchored to passages.
- **Reader mode:** clean typography, a table of contents, a language switcher for the content, and a step-by-step checklist mode on mobile for frontline staff.
- **Stage-list workflow builder** ("Stage 1: author's manager → Stage 2: any of Compliance, Legal"), not a free-form graph. The xyflow canvas is for process maps.
- **Ctrl+K everywhere:** jump to a document, person or action.
- **Setup wizard** for new tenants, and a product tour (already prototyped) for new users.
- **Accessible:** WCAG 2.2 AA, keyboard-first, light and dark themes, tenant accent color (see [UI.md](UI.md)).

## 12. Business model

- **Editions:**
  - *SaaS*: multi-tenant, per-seat subscription.
  - *On-premise*: annual license with support and updates.
- **Pricing shape:** charge for **authors and approvers**. **Readers** are cheap or a flat fee,
  so the whole company gets in and the acknowledgement loop works. Actual numbers come after pilot interviews.
- **Template packs:** included per industry. They're a sales argument, not a revenue line.
- **Services:** migrating existing SOPs, procedure writing, training. Valuable early revenue and the best source of product insight.
- **Go-to-market:** 2–3 **design partners** (bank or microfinance, health, NGO) before Phase 5.
  Build V2 only from what they actually ask for.
- **Open core:** the core is open source under **AGPL-3.0-only**. Enterprise features (SAML/LDAP/SCIM, SaaS control plane,
  signed evidence packages and audit anchoring, scheduled reports, AI) live in `ee/` under a commercial license ([ADR-0016](adr/0016-project-license-and-open-core.md)).

## 13. Roadmap

Each phase has a spec in [phases/](phases/README.md) with its own definition of done.

| Phase | Theme | Exit demo |
| --- | --- | --- |
| **0** | Foundations | Log in through Keycloak; layout shows tenant branding from the API; a settings change appears in the audit log; CI green |
| **1** | Organization and access | Import an org chart, define roles with scopes, invite users by email |
| **2** | Documents | Create typed, numbered documents with editor, attachments, links to related documents (such as forms), versions, diff, search |
| **3** | Approvals | Configure a stage workflow; approve or reject from the inbox and by email notification; deadline reminders |
| **4** | Distribution | Publish → required reading → acknowledgements → compliance dashboard. **MVP: start a pilot** |
| 5 | Enterprise hardening | SAML/LDAP, API and webhooks, on-prem package, license keys, retention |
| 6 | AI | Hybrid search, Q&A with citations, drafting and translation assistance |

### Success metrics for pilots

- New tenant is configured and has users invited in **≤ 1 day** (target: 15 minutes with a template pack)
- **≥ 90 %** of required acknowledgements completed within 14 days
- Median approval cycle time goes down versus the customer's baseline
- An auditor's evidence request is answered in **minutes**, not days

## 14. Open questions

| # | Question | Owner | Notes |
| --- | --- | --- | --- |
| 1 | ~~Project license and open-core split~~ | Project owner | **Decided 2026-12-06:** AGPL-3.0-only core + commercial `ee/` ([ADR-0016](adr/0016-project-license-and-open-core.md)). Remaining: CLA setup, commercial terms with a lawyer |
| 2 | Product name and brand | Project owner | "SGC" is generic. Code namespace is `Sgc`, which is easy to rename before Phase 2 |
| 3 | First vertical for template pack and pilot | Project owner | Bank/microfinance is the likely first |
| 4 | Price points | Project owner | After 5+ customer interviews |
| 5 | Creole content quality process | Project owner | AI-drafted HT strings need native review. Who reviews? |
| 6 | When a linked document (such as a form) gets a new effective version, are readers of the procedures that link to it notified, or asked to acknowledge again? | Project owner | Decide before the Phase 2 spec; ask the design partners |

## 15. Risks

| Risk | Mitigation |
| --- | --- |
| **Scope creep** (solo developer, large vision) | Phase specs with explicit out-of-scope sections. Nothing from V2/V3 before a pilot |
| Generic "configurable for everyone" product that fits no one | Template packs and a single first vertical |
| On-prem support burden | One container plus Postgres, health checks, documented backup and restore, license keys |
| Workflow engine complexity | Stage-based model only. Graph workflows are a non-goal |
| Losing to "free" SharePoint | Sell evidence, acknowledgements and positions, not "documents" |
| AI hallucination in compliance content | Answers always cite sources. AI drafts require human approval through the normal workflow |
