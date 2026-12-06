# ADR-0016: Project license and open-core model

- **Status:** Accepted
- **Deciders:** project owner
- **Date:** 2026-12-06
- **Related:** [ADR-0015](0015-dependency-licensing-policy.md), [vision §12](../vision.md#12-business-model)

> **Not legal advice.** Confirm the final choice with a lawyer before accepting outside contributions or signing the first customer.

## Context

- The repository was **public without a LICENSE file**. Legally that meant *all rights reserved*:
  people could view it (and fork it on GitHub under GitHub's terms), but nobody could use, modify or deploy it.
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

**Option B, open core:**

- **Core: `AGPL-3.0-only`.** The repository's `LICENSE` file is the verbatim AGPL-3.0 text.
  We choose *-only* rather than *-or-later* so a future license version can't be applied without the owner's decision.
- **Enterprise: commercial license, in `ee/` folders only:** `backend/src/Ee/*` modules and `web/src/ee/*`.
  Each `ee/` root gets its own `LICENSE` (commercial terms, drafted with a lawyer) when the first enterprise module is created.
  `ee/` code is loaded only when a valid license key is present (Phase 5).
- **Contributions:** accepted only after a CLA is in place (CLA Assistant GitHub app with an Apache-style individual CLA),
  so the owner can offer commercial licenses for core code too.

### The core / enterprise split

| Core (AGPL-3.0) | Enterprise (`ee/`, commercial) |
| --- | --- |
| Single-tenant operation; organization, positions, roles; OIDC sign-in via Keycloak (no "SSO tax") | SAML, LDAP/AD directory sync, SCIM provisioning |
| Documents, versions, approval workflows, acknowledgements, review cycles, search | Multi-tenant SaaS control plane (tenant provisioning, billing hooks) |
| Hash-chained audit log, viewer, CSV export, **chain verification** | Signed auditor evidence packages, external anchoring of the audit chain |
| Notifications, templates, basic dashboards | Scheduled compliance reports, AI features ([ADR-0013](0013-ports-and-adapters-for-deployment-parity.md), Phase 6) |

"Evidence by default" is a core product promise ([vision §5](../vision.md#5-product-principles)), so audit verification stays in core.

## Consequences

### Positive

- The repository is now genuinely open source (OSI-approved license), which is good for the portfolio and for trust.
- A competitor can't run a closed, modified SGC as a service: AGPL requires them to publish their changes.
- A clear upsell path: features large organizations need live in `ee/`.

### Negative / costs

- Two licenses in one repository. The boundary must be enforced in code.
- Some enterprises' policies forbid AGPL software. They become commercial-license prospects, or they walk away.
- No outside contributions until the CLA is set up.

### Follow-ups

- [ ] Owner: install CLA Assistant and publish the CLA text (before merging the first outside PR).
- [ ] Phase 0 A4: README license section ("AGPL-3.0-only core, commercial `ee/`"), with the copyright holder's legal name.
- [ ] Set the SPDX identifier `AGPL-3.0-only` in `web/package.json` (`license`) and in `Directory.Build.props` (`PackageLicenseExpression`).
- [ ] Architecture test: no core project references an `Ee` project (add it when the first `ee/` module appears).
- [ ] Commercial `ee/LICENSE` and on-prem license agreement, drafted with a lawyer before the first paying customer.
