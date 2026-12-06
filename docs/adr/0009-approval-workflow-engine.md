# ADR-0009: Own stage-based approval workflow engine

- **Status:** Accepted
- **Date:** 2026-12-06
- **Related:** [ADR-0007](0007-authorization-scoped-rbac-positions.md), [ADR-0008](0008-document-lifecycle-and-versioning.md), [ADR-0010](0010-domain-events-outbox-wolverine.md), [vision §8.2](../vision.md#82-approval)

## Context

Approvals are the heart of document control. They must follow the customer's hierarchy, support
parallel reviewers, deadlines, escalation, delegation and separation of duties, and they must be
fully auditable. Real-world approval needs are overwhelmingly **sequential stages with parallel
approvers inside a stage**. "Workflow" in the old docs also meant process documentation and
process execution. Those are out of scope here ([vision §4](../vision.md#4-positioning)).

## Decision

**Build a small, purpose-built approval engine in module `Workflows`. It's generic over a
*subject* (Documents is the first client) and uses a stage-based model, not a graph.**

### Definition (versioned JSON, immutable once published)

```jsonc
{
  "separationOfDuties": true,
  "stages": [
    {
      "key": "manager",
      "name": { "fr": "Validation du supérieur", "ht": "…", "en": "Manager approval" },
      "approvers": [ { "rule": "AuthorManager", "levels": 1 } ],
      "quorum": { "type": "All" },                 // All | Any | NOfM { n }
      "dueIn": "P3D",                              // ISO-8601 duration (business-day calendar: Phase 3)
      "reminders": ["P2D"],
      "escalation": { "after": "P5D", "to": { "rule": "AuthorManager", "levels": 2 } },
      "allowDelegation": true
    },
    {
      "key": "compliance",
      "approvers": [ { "rule": "RoleInScope", "roleId": "…", "scope": "DocumentUnit" } ],
      "quorum": { "type": "Any" }
    }
  ]
}
```

**Approver rules** (resolved through Organization/Access *Contracts* when a stage **activates**, not when the version is submitted):

| Rule | Meaning |
| --- | --- |
| `AuthorManager { levels }` | The position N levels above the author's position |
| `UnitHead { of: DocumentUnit\|AuthorUnit, levelsUp }` | Head position of a unit, or of an ancestor unit |
| `PositionHolder { positionId }` | Whoever currently holds that position (all holders, if several) |
| `RoleInScope { roleId, scope }` | Holders of a role whose scope covers the document's unit |
| `DocumentOwner` | Holder of the document's owner position |
| `SpecificUser { userId }` | A named person (discouraged; shown with a warning in the builder) |

### Runtime

- **WorkflowInstance** (aggregate root): `subject_type, subject_id, definition_id, definition_version, state (Running|Approved|Rejected|Cancelled), current_stage`.
  It's **locked to the definition version it started with**.
- **Approval task:** `assignee_user_id, via (rule and position resolved, for the audit trail), on_behalf_of_user_id?, due_at, state (Open|Approved|Rejected|Cancelled|Reassigned), comment`.
- Decisions go through the instance aggregate, so quorum is evaluated atomically. Optimistic concurrency uses Postgres `xmin`.
  When quorum is reached, the remaining open tasks become `Cancelled`.
- **Separation of duties:** the author is removed from every resolved set.
- **Empty resolution** (vacant position, or the author was the only candidate): escalate to the next level up, then to Tenant Admins. **Never auto-approve.**
- **Delegation:** if the assignee has an active delegation when the task is created, it's assigned to the delegate with `on_behalf_of`. Delegation never grants roles ([ADR-0007](0007-authorization-scoped-rbac-positions.md)).
- **Rejection** requires a comment, ends the instance as `Rejected`, and the subject decides what happens next (Documents moves the version back to `Draft`).
- **Timers** (due dates, reminders, escalation) are durable scheduled messages. Handlers re-check state, so they're idempotent.
- **Integration events** (in `Workflows.Contracts`): `ApprovalTaskAssigned`, `ApprovalTaskDecided`, `WorkflowCompleted { subjectType, subjectId, outcome }`.
  Documents reacts to `WorkflowCompleted`. Workflows never references Documents.
- **Definition selection:** by (subject type, document type, nearest org-unit ancestor), then the tenant default.

### UX constraints

- The builder is a **stage list** (add stage → pick rules → quorum → deadline), not a canvas.
- Email notifications **deep-link** to the task. There's **no tokenized one-click approve-from-email in the MVP**: forwarded emails and link scanners make it unsafe.

## Consequences

### Positive

- Covers ~90 % of real approval needs with a model admins understand.
- Fully auditable: every task records *why* this person was asked (rule and position).
- No external engine to deploy on-prem. The best showcase of domain modeling in the codebase.

### Negative / costs

- We own the engine's correctness. It needs a thorough test suite (rule resolution, quorum, delegation, escalation, concurrency).
- Conditional branching ("if amount > X") isn't supported. Workaround: separate definitions per document type or unit. Revisit only with pilot evidence.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Elsa Workflows 3 | Full general-purpose engine and designer: heavy, generic activity model, its own persistence and UI. Overkill for stage approvals |
| Temporal / Camunda | Excellent, but an extra service for on-prem and a learning curve for customers' IT |
| Graph/BPMN definitions (xyflow) | Harder for admins, harder to validate; xyflow stays for *process maps* (documentation) |
| Hardcoded approval chain | Not configurable per customer, which defeats the product's purpose |
