# ADR-0031: Plain tables instead of TanStack Table

- **Status:** Accepted
- **Date:** 2027-01-01
- **Deciders:** Project owner
- **Related:** [ADR-0012](0012-frontend-react-spa.md) (amended: "Table" in its Decision), [ADR-0015](0015-dependency-licensing-policy.md),
  [Phase 1](../phases/01-organization-and-access.md) task E11, [UI guidelines](../UI.md#4-performance-budget)

## Context

- **ADR-0012's Decision names** "TanStack Router (file-based), TanStack Query, Table and Form". It was written before any page existed.
- **The audit log is the package's only user** (Phase 0, G7). It maps six columns and a page of entries to rows and cells.
- **What the package is for, SGC doesn't do in the browser:** sorting, filtering, grouping and paging. Lists are filtered in SQL, never in memory after paging
  (`CLAUDE.md` rule 2), and paged and sorted there too, so the table ran with `manualPagination`.
  Nor does any page let users select rows, or hide, resize or reorder columns, and the vision asks for none of it.
- **It draws nothing:** the HTML, the styles, the narrow screens' blocks and the accessibility were already our own code.
- **The lists built since are rows that open a page** (`UserList`, `RoleList`, `MoreRows`), without it.
- **Its weight:** about 11.6 KB of JavaScript (gzip, measured 2027-01-01) on a page that had reached 148.7 KB of its 150 KB limit, just before it gained a filter.
- **Rule 7:** a package is added in the phase that needs it, and "if a short piece of our own code does the job, write it instead".

## Decision

**A table in the SPA is plain JSX over the page's rows. `@tanstack/react-table` is removed.**

This takes "Table" out of ADR-0012's Decision. The rest of ADR-0012 stands, TanStack Router, Query and Form included.

### Details

- **A table with several columns** lists them once, in an array: a key, a title and a function that gives the cell. Its header, its cells and the narrow screens' titles
  all come from it. `AuditLog` is the example.
- **Paging, sorting and filtering stay on the server.** The address holds the filter.
- **No grid component of our own.** A second table copies the pattern, and a shared component comes when two tables really share something.
- **When to come back to it:** a page where users select many rows to act on them, or choose, resize or reorder its columns.
  That's a hard problem in the sense of rule 7. TanStack Table (MIT, allowed by ADR-0015) would be the first candidate, on that page only, with a new ADR.

## Consequences

### Positive

- The audit log's page loads about 11.6 KB less. With its new filter, it's at 147 KB, where it would have been over the limit.
- One package less to update and check, and its core with it (`@tanstack/table-core`).
- The table reads like the rest of the code, with nothing to learn first.

### Negative / costs

- **A page that needs a real grid brings the package back,** and has to find the room for it, or load it on demand.
- **Nothing makes two tables alike.** Their look and their accessibility (titles, roles on narrow screens) are kept by `web.md` and by reviews.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keep TanStack Table (MIT), as ADR-0012 says | 11.6 KB for a loop over six columns. The filter wouldn't fit under the page's limit. |
| Keep it, and load the table after the page | The table is what the page is for: it would show a moment later, for a feature set that it doesn't use. |
| Raise the page's limit | The limit is there for slow and mobile connections (`docs/UI.md`). It would be raised for code that does nothing for the user. |
| A `DataTable` component of our own | One user. Its options would be guesses about tables that don't exist yet. |
