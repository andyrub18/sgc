# ADR-0012: Frontend: React SPA (Vite + TanStack Router) with generated API client

- **Status:** Accepted, amended by [ADR-0025](0025-spa-pages-served-by-a-middleware.md) and [ADR-0031](0031-plain-tables-instead-of-tanstack-table.md)
- **Date:** 2026-12-06
- **Related:** [ADR-0003](0003-monorepo-and-rewrite-strategy.md), [ADR-0006](0006-authentication-keycloak-oidc-bff.md), [UI guidelines](../UI.md)

## Context

The prototype is a TanStack Start app (SSR plus server functions, better-auth, Drizzle). With a
.NET backend, the Start server becomes a second backend with its own auth, deployment and
runtime. SGC is an authenticated internal application: no SEO, so no need for server-side rendering.
The prototype's React components, Tailwind tokens, Paraglide translations (FR/HT/EN) and product
tour are worth keeping. Server functions gave end-to-end types, and we want to keep that safety.

## Decision

**`web/` is a client-side SPA: Vite, React 19, TanStack Router (file-based), TanStack Query,
Table and Form, Tailwind v4, Paraglide JS, TipTap. It's served by the .NET host from the same origin,
and it talks to the API through a client generated from the backend's OpenAPI document.**

### Details

- **Serving:**
  - Production: `npm run build` output goes into the host's `wwwroot`, served with static files plus `MapFallbackToFile("index.html")`. Same origin, so no CORS and the cookie works ([ADR-0006](0006-authentication-keycloak-oidc-bff.md)).
  - Dev: the Vite dev server proxies `/api` and `/bff` to the backend (wired by Aspire).
- **API client:** ASP.NET Core generates `/openapi/v1.json`. `openapi-typescript` produces `web/src/api/schema.d.ts`, and a thin `openapi-fetch` wrapper:
  - adds `X-CSRF: 1`;
  - sends same-origin credentials;
  - maps ProblemDetails (RFC 9457) to typed errors;
  - turns `401` into a navigation to `/bff/login?returnUrl=…`.
  - **The generated file is committed. CI regenerates it and fails on diff.**
- **Data:** TanStack Query for server state. Query keys are defined next to the API calls per feature. No global client store unless proven necessary.
- **Routing and i18n:** TanStack Router file routes. Paraglide's URL-prefix strategy stays (`/fr/…` default, `/ht/…`, `/en/…`).
  UI strings live **only** in `web/messages/{fr,ht,en}.json`. Dates and numbers are formatted with `Intl` using the active locale.
- **Session:** `GET /bff/user` is loaded in the authenticated layout route's (`_main`) `beforeLoad`. Unauthenticated users go to the public landing page.
- **Theming:** light/dark (existing provider), plus the tenant accent color as a CSS variable from the branding API.
  **No raw hex colors in components.** Use tokens from `styles.css`.
- **Editor:** TipTap with a restricted node and mark set matching the server-side schema ([ADR-0008](0008-document-lifecycle-and-versioning.md)).
- **Quality:** Biome (format and lint, a11y rules on), `tsc --noEmit`, Vitest + Testing Library, Playwright for E2E smoke tests.
- **Dependencies:** **exact versions** with a committed lockfile. No `latest`, no nightlies.

### Removed from the prototype

`@tanstack/react-start`, server functions, `better-auth`, `drizzle-*`, `pg`, `nitro`, `i18next` (unused since Paraglide), `@faker-js/faker` (from runtime deps).

## Consequences

### Positive

- One backend, one auth system, one deployable (the host serves the SPA).
- End-to-end types survive through OpenAPI generation, and they're language-agnostic.
- Prototype UI work is reused.

### Negative / costs

- First load is a client render (fine for an internal app; mitigated with route-level code splitting).
- OpenAPI quality matters: endpoints must declare response types and ProblemDetails precisely.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Keep TanStack Start as a BFF | Two servers, duplicated auth and session logic; SSR not needed |
| Next.js | Same SSR/BFF duplication; heavier framework coupling |
| Blazor | Loses the existing React work, and TipTap/xyflow need JS interop |
| Hand-written API client | Drifts from the backend; generation is cheap and checked in CI |
