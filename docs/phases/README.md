# Delivery phases

Each phase is a vertical increment with a demo at the end. The phase spec **is the backlog**:
contributors and agents implement what it lists, and record anything else under *Follow-ups*.

| Phase | Spec | Status |
| --- | --- | --- |
| 0 Foundations | [00-foundations.md](00-foundations.md) | Done |
| 1 Organization and access | [01-organization-and-access.md](01-organization-and-access.md) | Ready |
| 2 Documents | *to be written* (`/phase-spec 2`) | Not started |
| 3 Approvals | *to be written* | Not started |
| 4 Distribution (**MVP**) | *to be written* | Not started |
| 5 Enterprise hardening | *to be written* | Not started |
| 6 AI | *to be written* | Not started |

The roadmap and exit demos are in [vision §13](../vision.md#13-roadmap).
The prototype's phases (authentication, main layout, SOP index) are archived in
[archive/prototype/phases/](../archive/prototype/phases/). Their UI ideas are reused, their implementation isn't.

## Phase spec format

Write the next spec just before starting the phase (not earlier), with the `/phase-spec` skill. Every spec contains:

1. **Goal and exit demo:** what we can show at the end, as a script.
2. **Scope:** in, and explicitly *out*.
3. **Workstreams and tasks:** checkboxes. Each task has acceptance criteria and names the ADRs it implements.
4. **Definition of done:** quality gates that apply to the whole phase.
5. **Risks and open questions.**
6. **Follow-ups:** ideas found during the phase that belong later.

## Working a phase

1. Pick the next unchecked task. Create a short-lived branch (`feat/p0-tenant-branding`).
2. Plan (files, tests), implement, run the quality gates, open a PR. Tick the box in the spec in the same PR.
3. When every box is ticked and the definition of done holds, run the exit demo, set the phase status to *Done*, and write the next spec.
