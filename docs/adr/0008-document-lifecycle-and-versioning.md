# ADR-0008: Document lifecycle: status on the version, effective version pointer

- **Status:** Accepted
- **Date:** 2026-12-06
- **Related:** [ADR-0009](0009-approval-workflow-engine.md), [ADR-0011](0011-search-postgres-first.md), [vision §8.1](../vision.md#81-document-lifecycle-per-version)

## Context

The prototype stored `status` and an integer `version` on the document row. In document control,
a procedure usually has **an effective version in force and a revision in progress at the same
time**, and history must be preserved forever. Auditors ask "which version was in force on
date X, who approved it, who acknowledged it?"

## Decision

**Split *Document* (stable identity) from *Version* (content and status). Status lives on the
version. The document points to its single effective version.**

### Shapes (module `Documents`)

- **Document:** `id, tenant_id, type_id, ref_code, title, folder_id, org_unit_id, owner_position_id, effective_version_id?, state (Active|Retired), retired_at?`
  - `org_unit_id` is the authorization scope ([ADR-0007](0007-authorization-scoped-rbac-positions.md)).
  - `owner_position_id` is a position, not a person.
- **Version:** `id, document_id, major, minor, status, significance (Minor|Major), change_summary, custom_fields jsonb, effective_from?, review_due_on?, workflow_instance_id?, created_by, submitted_at?, approved_at?, superseded_at?`
- **Version content:** `version_id, language (fr|ht|en), is_source, content_json (ProseMirror/TipTap), content_text`, or a `primary_file_id` for uploaded-file documents.
  One version may carry several languages, which are approved together.

### Version state machine

`Draft → InReview → Approved → Effective → Superseded`, plus `InReview → Draft` (changes requested, or withdrawn by the author).

### Invariants, enforced in the aggregate AND by the database:

1. At most one `Effective` version per document (partial unique index `WHERE status = 'Effective'`).
2. At most one open revision (`Draft | InReview | Approved`) per document (partial unique index).
3. Content is editable **only in `Draft`**. `Effective` and `Superseded` versions are immutable forever.
4. Promotion to `Effective` and demotion of the previous one to `Superseded` happen in **one transaction**.

### Numbering

- **Reference code** (`SOP-CRD-012`): generated from the document type's pattern
  (tokens `{TYPE}`, `{UNIT}`, `{SEQ:000}`, `{YYYY}`) using a per-(tenant, type, unit) counter row locked during generation.
  **Immutable** once assigned, even if the document moves.
- **Version number:** the first effective version is `1.0`. A minor revision gives `1.1`. A major revision gives `2.0`.
  Drafts display as "2.0 (draft)".

### Rules

- **Effective dates:** approval may set a future `effective_from`. A durable scheduled message promotes the version at that time.
- **Significance:** *minor* means editorial changes. It doesn't trigger re-acknowledgement, and it may use a lighter workflow (configured per document type).
  *Major* requires the full workflow and re-acknowledgement.
- **Derived UI states** (never stored):

  | Shown as | Condition |
  |---|---|
  | Draft | No effective version |
  | Published | Effective version, no open revision |
  | Under revision | Effective version and an open revision |
  | Archived | Document retired |

- **Attachments** belong to a version. A new revision carries them forward by reference (same blob, new link row).
- **Content safety:** the server validates `content_json` against the allowed TipTap node/mark schema (no raw HTML nodes),
  extracts `content_text` itself (never trusts the client's copy), and renders HTML server-side for emails and PDF from the allowed node set only.

## Consequences

### Positive

- Point-in-time questions ("what was in force on 2027-03-01?") have exact answers.
- Readers keep seeing the effective version while authors revise. Diff is always effective vs. revision.
- The database enforces the invariants, so concurrency bugs can't create two effective versions.

### Negative / costs

- More tables and joins than the prototype. Lists need the effective version's title and status, so add indexes accordingly.
- Multilingual content per version adds UI complexity (language tabs in the editor).

## Alternatives considered

| Option | Why not |
| --- | --- |
| Status and version on the document row (prototype) | Can't have "effective + draft" at the same time; loses history |
| Copy-the-whole-document per version | Breaks stable identity (references, acknowledgements, links) |
| Git-like storage of content | Overkill; diffs are computed on `content_text` instead |
