# ADR-0006: Authentication delegated to Keycloak (OIDC) behind a cookie BFF

- **Status:** Accepted, amended by [ADR-0021](0021-session-cookie-keeps-the-id-token.md) (the session cookie keeps the ID token, for sign-out)
  and [ADR-0027](0027-keycloak-sends-the-invitation.md) (the local user is found at sign-in, never created there)
- **Date:** 2026-12-06
- **Related:** [ADR-0005](0005-multi-tenancy-shared-database-rls.md), [ADR-0007](0007-authorization-scoped-rbac-positions.md), [ADR-0012](0012-frontend-react-spa.md)

## Context

Enterprise customers require: local accounts with password policies, LDAP/Active Directory,
SSO with their identity provider (Entra ID, Google Workspace, SAML IdPs), MFA, brute-force
protection, and invitation-only access. No public sign-up. (The prototype had an open
sign-up endpoint.) Building SAML, LDAP federation and MFA ourselves is months of
security-critical work with no product differentiation.

## Decision

**Authentication is delegated to Keycloak over OpenID Connect. The SGC host is a confidential
OIDC client that keeps the user session in a secure cookie (Backend-for-Frontend pattern).
Authorization stays in SGC ([ADR-0007](0007-authorization-scoped-rbac-positions.md)).**

### Identity provider

- Keycloak (Apache-2.0), run as a separate container.
- Keycloak owns: credentials, password policy, MFA, brute-force protection, email verification
  and password reset, LDAP/AD user federation, and brokering to external OIDC/SAML IdPs.
- **Self-registration is disabled.** Users come from invitations (SGC creates the Keycloak user through the Admin API) or from federation.
- **Realm strategy:** on-prem uses one realm. SaaS targets one realm using Keycloak *Organizations* (one organization per tenant, per-organization IdP brokering).
  **Validate with a spike before Phase 5**, with realm-per-tenant as the fallback.
- Dev: Aspire starts Keycloak with a realm import from `deploy/keycloak/`, which includes test users.

### BFF session (no tokens in the browser)

- ASP.NET Core `AddOpenIdConnect` (authorization code + PKCE) and `AddCookie`.
- Cookie: `__Host-sgc`, `HttpOnly`, `Secure`, `SameSite=Lax`, sliding expiry (default 8 h) with an absolute cap (default 12 h), both configurable per tenant.
- Endpoints: `GET /bff/login?returnUrl=…` (local return URLs only), `POST /bff/logout` (also ends the Keycloak session), `GET /bff/user` (current user, tenant, locale, permissions summary).
- **CSRF:** every `/api/*` request must carry the header `X-CSRF: 1`. With CORS closed, a cross-site page can't send custom headers, and `SameSite` blocks the cookie on cross-site sub-requests anyway.
- `/api/*` returns `401` (never a redirect) when unauthenticated. The SPA then navigates to `/bff/login`.
- The host doesn't forward user tokens anywhere in the MVP, so access/refresh tokens are **not stored** in the cookie.
  If that changes, use a server-side ticket store.
- Data Protection keys are persisted in Postgres so sessions survive restarts and work across instances.

### Local user record (JIT provisioning)

- On sign-in (`OnTokenValidated`), the Identity module upserts a local `User` keyed by **(issuer, subject)**. Never by email.
- The cookie principal gets the local claims `sgc:user_id` and `sgc:tenant_id`. Application code uses only these.
- A user whose tenant can't be determined, or who isn't invited/active in SGC, is rejected with a friendly page.

### Machine access (later)

- Public API (Phase 5): JWT bearer tokens from Keycloak client-credentials clients, scoped per tenant.

### Testing

- Integration tests replace OIDC with a test authentication handler that issues the same local claims.

## Consequences

### Positive

- LDAP, SAML, OIDC brokering and MFA from day one. Our auth spec ([prototype phase 1](../archive/prototype/phases/01-Authentication.md)) is covered.
- No tokens in browser storage, so an XSS can't exfiltrate long-lived credentials.
- Swappable: any OIDC provider works (Entra ID directly, Authentik, Zitadel) with configuration only.

### Negative / costs

- Keycloak is a JVM service (~0.5–1 GB RAM) that on-prem customers must run. Mitigated with a preconfigured container and realm export.
- The login page is Keycloak's. It needs a custom theme to match SGC branding (Phase 5; Keycloakify is an option).
- Two places to reason about a user (Keycloak and the local `User`). The rule: **identity in Keycloak, everything business-related in SGC**.

## Alternatives considered

| Option | Why not |
| --- | --- |
| ASP.NET Core Identity + own LDAP/SAML | Months of security-critical work; SAML libraries are niche; MFA, lockout and resets all on us |
| Duende IdentityServer | Commercial license above a revenue threshold (see [ADR-0015](0015-dependency-licensing-policy.md)) |
| OpenIddict (own OIDC server) | Great library, but we'd still build LDAP/SAML federation and the login UX |
| SPA holding tokens (PKCE in browser) | Tokens exposed to XSS; current best practice for first-party apps is BFF |
| Keep better-auth (prototype) | Node-only; the backend is now .NET |
