# ADR-0024: Endpoints without a permission

- **Status:** Accepted
- **Date:** 2026-12-11
- **Deciders:** Project owner
- **Related:** [ADR-0007](0007-authorization-scoped-rbac-positions.md) (amended: the allow-list in its Guardrails), [ADR-0006](0006-authentication-keycloak-oidc-bff.md),
  [ADR-0012](0012-frontend-react-spa.md), [ADR-0021](0021-session-cookie-keeps-the-id-token.md),
  [Phase 0](../phases/00-foundations.md) tasks C6, C7, D2, D4, I2 and I6

## Context

- **ADR-0007's Guardrails** say: "An integration test lists every endpoint in `EndpointDataSource` and fails if any lacks authorization metadata,
  except a small explicit allow-list (`/health*`, `/bff/login`, OIDC callbacks)."
- **Since then, Phase 0 decided three more endpoints without a permission,** each in its own task:
  - D2: `POST /bff/logout` is anonymous (`AllowAnonymous()`), so a browser whose session already ended gets `/` instead of a 401.
    It requires `X-CSRF: 1`, deletes the cookie, and returns Keycloak's end-session URL, or `/` without a session (ADR-0021).
  - C6 (2026-12-07, the owner's decision): the OpenAPI document, `GET /openapi/{documentName}.json`, is served in every environment except Production,
    where it would lay out the whole API. The web client is generated from the copy the build writes, which needs no endpoint.
  - C6: Scalar's API reference is served in Development only. `Scalar.AspNetCore` maps four endpoints under `/scalar/`: the page and three assets it serves itself.
- **The OpenID Connect callbacks aren't endpoints.** The OpenID Connect handler answers `/signin-oidc` and `/signout-callback-oidc` inside the authentication middleware,
  so they never appear in `EndpointDataSource`. Tenant resolution runs before it (E1), so a callback without its tenant gets 404 `tenancy.tenant.not_found`.
- **D4 made every other endpoint use `RequirePermission(…)`,** `GET /bff/user` and `PATCH /api/v1/me/preferences` included. The test can therefore require a
  `PermissionRequirement`, not just any authorization metadata. It treats `AllowAnonymous()` as no permission, whatever else the endpoint has.
- **Task I2 enforces the list the code has** (`EndpointAuthorizationTests`, pull request #44): health, `GET /bff/login`, `POST /bff/logout`,
  the OpenAPI document and Scalar. So the binding text of ADR-0007 and the enforced list disagree, and an accepted ADR's text can't change.
- **Task I6 will serve the SPA from the Host** (ADR-0012: the build output in `wwwroot`, and a fallback to `index.html`).
  - If it serves them through endpoints (`MapStaticAssets`, `MapFallbackToFile`), the shell and its assets become endpoints without a permission:
    the browser loads them before anyone signs in, on the public landing page `/` too.
  - Their file names change with each build.

## Decision

**An endpoint goes without a permission only when it must answer without a session and holds no tenant data. The list lives in `EndpointAuthorizationTests`,
with the reason for each entry, and replaces ADR-0007's.**

### The rule stays

Every endpoint has `RequirePermission(…)` (ADR-0007, D4). `AllowAnonymous()` counts as having no permission, so an endpoint that uses it needs an entry too.

### What may go without a permission

An endpoint needs all four:

1. **It must answer without a session, or before one exists:** an orchestrator's probe, signing in and out, or what the browser loads before signing in.
2. **It reads and changes no tenant's data,** except the caller's own session. Signing out records `UserSignedOut` for that session's user (ADR-0014).
3. **It requires `X-CSRF: 1`** (`RequireCsrfHeader()`) if it changes state.
4. **It isn't mapped in Production** if it describes the API rather than serving the app.

Tenant resolution still runs first for all of them, except the health endpoints (E1).

### The list on 2026-12-11

| Endpoint | Why it has no permission | From |
| --- | --- | --- |
| `/health/live`, `/health/ready` (any method) | The orchestrator's probes. They short-circuit before tenant resolution. Readiness checks the database, not any tenant's rows | C7, E1 |
| `GET /bff/login` | A navigation that starts sign-in, before any session | ADR-0006, ADR-0007 |
| `POST /bff/logout` | It ends the caller's session, if there is one. It's anonymous, so a browser whose session already ended gets `/` instead of a 401. It requires `X-CSRF: 1` | D2, ADR-0021 |
| `GET /openapi/{documentName}.json` | The API's description, never data. It's not served in Production | C6 |
| `GET /scalar/…` (by prefix) | Scalar's API reference and the assets it serves itself, in Development only | C6 |

The OpenID Connect callbacks stay outside the list: they aren't endpoints (see Context). `HostPipelineTests` checks that `/signin-oidc` gets its tenant first.

### Where the list lives

- **`EndpointAuthorizationTests`** (`Sgc.IntegrationTests`) holds it, with the reason for each entry:
  - exact entries by "METHODS /route";
  - prefix entries for the endpoints a package or the build names (Scalar's assets today, the SPA's after I6).
- **The test reads the real Host's endpoints.** It fails on an endpoint without a permission that isn't listed, and on an entry that matches nothing.
- **This ADR's table is a snapshot.** The test is the current list.

### Adding an entry

- **An endpoint that meets the four conditions** needs only its entry and reason in the test, reviewed in its pull request. The owner merges.
- **An endpoint that doesn't** needs a new ADR.

I6's SPA meets them: its shell and assets are the same files for every tenant, the browser loads them before signing in, and they read no data.
The SPA reads the tenant's branding through `/api`, behind a permission. Its entry should match the built files only, so that it can't let an `/api` route through.

## Consequences

### Positive

- The ADR and the enforced list agree again. The list has one home, with a reason per entry, and each change to it shows up in a pull request.
- Routine entries, such as the SPA's in I6, need no ADR each. An endpoint that would expose tenant data without a permission still needs one.
- Condition 4 keeps any future description of the API out of Production, as C6 decided for the OpenAPI document and Scalar.

### Negative / costs

- **A prefix entry admits every endpoint under it,** including one a package update adds. Scalar's runs in Development only.
  The SPA's must stay narrow (built files only, never `/api` or `/bff`).
- **The four conditions take judgment.** The test can't tell whether an endpoint reads tenant data; reviewers must.
- **The current list is in a test file, not in an ADR.** This ADR's table will age.

### Follow-ups

- Once this ADR is accepted, ADR-0007's status line becomes "Accepted, amended by ADR-0024", in the ADR and in the index.
- The I2 note in [Phase 0](../phases/00-foundations.md) then drops this from its open points.
- I6 adds the SPA's entries, with their reasons, if it serves the SPA through endpoints.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keep ADR-0007's list, and make `POST /bff/logout` require a session | A browser whose session already ended (an expired cookie, or another tab that signed out) would get a 401 when signing out, and the SPA would have to treat that 401 as a success. |
| Keep ADR-0007's list, and put the OpenAPI document and Scalar behind a permission (say `api.docs.read`) | In Development, every look at the reference would need a Keycloak sign-in first, for a description that holds no data. Production doesn't serve either one, and the web client uses the copy the build writes. |
| List every entry in an ADR, one ADR per change | A Scalar update or the SPA's build could need a new ADR for files that hold no data. That's heavy for a solo team, and the test already holds the list with reasons and fails when it drifts. |
| Mark each endpoint where it's mapped (`.AllowWithoutPermission("reason")`), with no central list | The reason would sit next to the code, but the exceptions would be spread over the modules and the Host, with no one place that shows everything reachable without a permission. A module could add one without touching a file that review watches for this. |
