---
paths:
  - "docs/**"
---

# Documentation conventions

- **ADRs** (`docs/adr/`):
  - Use `0000-template.md` and the next free number, with a kebab-case file name. Status starts as `Proposed`.
  - Once an ADR is `Accepted`, **its content is immutable**. Only the status line may change (`Superseded by ADR-XXXX`). Changes go in a new ADR.
  - Every ADR lists at least two genuine alternatives with the reason each was rejected.
  - Add every new ADR to the index table in `docs/adr/README.md`.
- **Phase specs** (`docs/phases/`):
  - Follow the format in `docs/phases/README.md`. Tasks are checkboxes with acceptance criteria and ADR references, and each is PR-sized (≤ ~1 day).
  - Tick a task's box in the same PR that implements it. Out-of-scope discoveries go under *Follow-ups*.
- **Vision** (`docs/vision.md`):
  - Living document. Update "Last reviewed" when you change it.
  - Glossary changes ripple into code names, so call them out explicitly in the PR.
- **Archive** (`docs/archive/`): read-only history. Never update or implement from it.
- **Style:**
  - Plain English, short sentences, absolute dates (`YYYY-MM-DD`). Tables for comparisons. Relative links between docs.
  - Use real headings (not bold lines as headings) and blank lines around lists, tables and code blocks (markdownlint clean).
