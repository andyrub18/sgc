# ADR-0015: Dependency licensing policy

- **Status:** Accepted, amended by [ADR-0026](0026-licenses-of-build-only-dependencies.md)
- **Date:** 2026-12-06
- **Related:** [ADR-0016](0016-project-license-and-open-core.md), [ADR-0013](0013-ports-and-adapters-for-deployment-parity.md)

## Context

SGC is public, and will be sold as SaaS and as on-prem licenses. Several popular .NET libraries
moved to commercial licenses in 2024–2025, and some JavaScript packages use non-OSI
"source-available" licenses. One careless `dotnet add package` could create a legal or cost
problem for us *and* for on-prem customers.

## Decision

### Allowed without discussion (libraries linked into our code)

MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, MS-PL, PostgreSQL, Zlib, 0BSD, Unlicense,
MPL-2.0 (file-level copyleft), and LGPL-2.1/3.0 (used as unmodified packages).

### Needs a `Proposed` ADR first

- GPL or AGPL **libraries** linked into the application
- Source-available licenses (BUSL/BSL, SSPL, Elastic License, Commons Clause, FSL…)
- Any commercial or dual license, or license-key-gated package, including "free under $X revenue"

### Separate processes are fine

Services run as separate containers (PostgreSQL, Keycloak (Apache-2.0), ClamAV (GPL-2.0), Gotenberg (MIT), the object store)
don't link with our code. List them in `deploy/THIRD_PARTY.md` with their licenses.

### Known packages to avoid, and what to use instead

| Avoid | Reason | Use instead |
| --- | --- | --- |
| MediatR ≥ 13 | Commercial license | Plain handlers; Wolverine for messaging ([ADR-0010](0010-domain-events-outbox-wolverine.md)) |
| AutoMapper ≥ 15 | Commercial license | Manual mapping or Riok.Mapperly (Apache-2.0) |
| MassTransit ≥ 9 | Commercial license | Wolverine (MIT) |
| FluentAssertions ≥ 8 | Commercial license | Shouldly or AwesomeAssertions |
| Duende IdentityServer / BFF | Commercial above a revenue threshold | Keycloak + our minimal BFF ([ADR-0006](0006-authentication-keycloak-oidc-bff.md)) |
| Moq | 2023 SponsorLink trust incident | NSubstitute |

### Hygiene

- **NuGet:** Central Package Management (`Directory.Packages.props`), exact versions, `packages.lock.json` with locked-mode restore in CI.
- **npm:** exact versions, committed lockfile, `npm ci` in CI.
- **Updates:** Renovate or Dependabot, grouped weekly. A license change in an update blocks the merge.
- **CI license gate** (Phase 0 stretch, Phase 1 required): generate NuGet and npm license reports and fail on anything outside the allowed list
  unless it's explicitly waived in `deploy/license-waivers.json` with an ADR reference.

## Consequences

**Positive:** no licensing surprises for us or customers. The policy is explicit for contributors and agents.
**Negative:** a few well-known libraries are off the table. The replacements are mature.
