# ADR-0016: Project license and open-core model

- **Status:** **Proposed**. Needs a decision from the project owner.
- **Date:** 2026-12-06
- **Related:** [ADR-0015](0015-dependency-licensing-policy.md), [vision §12](../vision.md#12-business-model)

> **Not legal advice.** Confirm the final choice with a lawyer before accepting outside contributions or signing the first customer.

## Context

- The repository is **public but has no LICENSE file**. Legally that means *all rights reserved*:
  people may view it (and fork it on GitHub under GitHub's terms), but nobody may use, modify or deploy it.
  So it isn't open source yet.
- Goals pull in different directions:
  1. **Portfolio:** visible, reusable code is attractive.
  2. **Business:** revenue from SaaS and on-prem licenses.
  3. **Protection:** stop a competitor from hosting our work as a competing SaaS.
- Contributions may come in. The license also decides whether we can relicense or dual-license later.

## Options

| Option | Summary | Pros | Cons |
| --- | --- | --- | --- |
| **A. AGPL-3.0 + commercial dual license** | Everything under AGPL. Customers who don't want AGPL obligations buy a commercial license | Strong protection against SaaS cloning; OSI open source; proven model | Needs a **CLA** from contributors to allow dual licensing; some enterprises avoid AGPL entirely (which can be the point: they buy) |
| **B. Open core** (AGPL-3.0 core + `ee/` commercial) | Core is AGPL. Enterprise features live in `ee/` under a source-available commercial license | Clear upsell; core stays genuinely useful; used by GitLab, Cal.com, Mattermost | Two licenses in one repo; must decide carefully what's "enterprise" |
| **C. Apache-2.0 or MIT** | Fully permissive | Best for adoption and portfolio; simplest | Anyone, including competitors, may sell hosted SGC; revenue only from hosting and services |
| **D. Functional Source License (FSL) / BUSL** | Source-available. Competing commercial use is forbidden. Each release converts to Apache/MIT after 2 years (FSL) | Simple protection with eventual openness | **Not OSI open source**; some contributors and companies avoid it |

## Recommendation

**Option B: AGPL-3.0 core plus a commercial `ee/` directory, with a lightweight CLA** (e.g. via the CLA Assistant GitHub app).

- **Core (AGPL-3.0):** tenancy (single tenant), organization, roles, documents, versions, approval workflows,
  acknowledgements, search, audit log. That's a complete document-control system for one organization.
- **Enterprise (`ee/`, commercial):** SAML/LDAP/SCIM provisioning, multi-tenant SaaS control plane, audit export, verification and external anchoring,
  advanced compliance reports, AI features, priority support.

  Be careful about putting basic SSO behind a paywall ("SSO tax"). OIDC login through Keycloak stays in core. Only directory sync and SAML are in `ee/`.
- Code layout: `backend/src/Ee/*` modules, and `web/src/ee/*`, registered only when a valid license key is present.

## Decision

*Pending.* Until it's decided:

1. Add a placeholder `LICENSE` stating "Copyright (c) 2026 <owner>. All rights reserved." That makes the current state explicit.
2. Don't merge outside contributions.
3. Keep module boundaries such that `ee/` features could be split out later (they're separate modules anyway, per [ADR-0002](0002-modular-monolith-dotnet.md)).

## Consequences

Whatever we choose determines: the CLA requirement, the `ee/` layout, the license-key feature (Phase 5),
and what we may say publicly ("open source" is only accurate for options A–C).
