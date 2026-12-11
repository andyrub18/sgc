# ADR-0025: The Host serves the SPA's pages through a middleware, not a fallback endpoint

- **Status:** Accepted
- **Date:** 2026-12-11
- **Deciders:** Project owner
- **Related:** [ADR-0012](0012-frontend-react-spa.md) (amended: the *Serving* line in its Details), [ADR-0006](0006-authentication-keycloak-oidc-bff.md),
  [ADR-0024](0024-endpoints-without-a-permission.md), [Phase 0](../phases/00-foundations.md) tasks G1, I2 and I6

## Context

- **ADR-0012's Details say:** "Production: `npm run build` output goes into the host's `wwwroot`, served with static files plus `MapFallbackToFile("index.html")`."
- **What serving the SPA must keep:**
  - **Same origin, one container.** The Host serves the SPA itself, so the session cookie needs no CORS (ADR-0006). On-premise is "a single container plus Postgres" ([vision](../vision.md)).
  - **Every page route gets `index.html`.** The SPA's router handles `/fr/…`, `/ht/…` and `/en/…`, and shows its own page for a route it doesn't know.
  - **The API's error statuses.** An unknown route is a 404 problem (`http.not_found`) whatever the method. A known route's wrong method is a 405.
    The SPA has messages for the framework's 400, 404 and 500, and API clients read the status.
- **What I6 measured on 2026-12-11**, on a publish of the real build with an API route that takes GET and PUT. The real Host's tests showed the last two rows again:
  - ASP.NET Core's routing applies a route's HTTP methods when it picks candidates, before it checks the route's constraints.
    A catch-all route is therefore a candidate on every path, even one its constraint refuses, such as `/api/…`.
  - With the fallbacks below in place:

    | Page fallback | `GET /api/v1/nowhere` | `POST /api/v1/nowhere` | `DELETE` on the route that takes GET and PUT |
    | --- | --- | --- | --- |
    | `MapFallbackToFile("index.html")`, which takes GET and HEAD only | 200, the page (should be 404) | 405 (should be 404) | 405 |
    | The same, constrained to paths outside `/api` and `/bff` | 404 | 405 (should be 404) | 405 |
    | A fallback that takes every method, constrained the same way | 404 | 404 | 404 (should be 405) |
    | A middleware after routing, for requests no endpoint matched | 404 | 404 | 405 |

  - `MapStaticAssets`, run from a build rather than a publish, adds its own catch-all (`{**path:file}`, GET and HEAD) for files added to `wwwroot` since the build,
    unless the setting `ReloadStaticAssetsAtRuntime` is `false`. In the real Host's tests it turned `POST /api/v1/nowhere` into a 405 too (measured).
- **Caching:** `MapStaticAssets` serves a file under its own name with `no-cache` and an ETag. It caches for good only the copies it names with its own fingerprint,
  which Vite's `index.html` never references. Vite already names each file under `assets/` after its content (G1). `theme-init.js` keeps its name (G1).

## Decision

**The Host serves the built files with `MapStaticAssets`, and the SPA's pages with a middleware after routing: a GET or HEAD that no endpoint matched,
outside `/api`, `/bff` and `/health`, for a path without a file extension, gets `index.html`. The Host maps no fallback or catch-all endpoint.**

This replaces "static files plus `MapFallbackToFile("index.html")`" in ADR-0012. The rest of ADR-0012 stands: the build output in `wwwroot`, served from the same origin.

### Details

- **`UseWebApp()`** (Shared.Infrastructure, `Http`) is called last in `Program.cs`. It does nothing unless the web root holds `index.html`:
  in development Vite serves the SPA, and the Host's behavior doesn't change.
- **Built files:** `MapStaticAssets`, with Brotli or gzip and an ETag.
  - Files under `assets/` get `public, max-age=31536000, immutable`, through a convention on those endpoints.
  - `index.html` and `theme-init.js` keep `no-cache`, so a new build reaches users at once.
  - Nothing goes in `web/public/assets/`, whose files would keep their names.
- **Pages:** the middleware serves `/index.html` with `no-cache`. Every other request goes on unchanged, so routing's 404s and 405s stay as they were.
  `/health` is left out so that a health check at a wrong path gets a 404, not the page's 200.
- **`ReloadStaticAssetsAtRuntime`:** `UseWebApp` sets it to `false`, so a build serves like a publish and no catch-all endpoint appears.
- **Authorization ([ADR-0024](0024-endpoints-without-a-permission.md)):**
  - `EndpointAuthorizationTests` allows the built files' endpoints by a predicate: they have a `StaticAssetDescriptor`, and their route isn't under `/api`, `/bff` or `/_content`.
    A package's own files would be served under `/_content` and need an entry of their own.
  - The pages aren't endpoints. Like the OpenID Connect callbacks, they're named in the test's comment, beside the list.
  - Tenant resolution runs before both, as for every request except the health endpoints.

## Consequences

### Positive

- The API's error statuses hold, under `/api` too: an unknown path is a 404 whatever the method, and a known route's wrong method is a 405. `WebAppTests` checks both.
- The page rule is one short C# method, tested case by case. A route template would need a regex constraint, with `\x2F` for `/`,
  and a second route for `/`, which a constrained catch-all refuses.
- Same origin and one container, as ADR-0006, ADR-0012 and the vision ask.
- A deploy reaches users at once, and content-named files are cached for good.

### Negative / costs

- **The pages don't appear in `EndpointDataSource`.** The allow-list test can't see them, so the "one place" that ADR-0024 wanted holds only through a comment there and `backend.md`.
- **Order matters.** The middleware must come after tenant resolution; `HostPipelineTests` checks that a page without its tenant gets 404 `tenancy.tenant.not_found`.
- **A path whose last segment has a dot counts as a file.** A page route with such a parameter (`/fr/users/jean.dupont`) would need the rule changed. No route has one yet.
- **Caching under `assets/` goes by the folder's name.** A file put there unhashed would be cached for a year under a fixed name. `web.md` forbids it.
- **The Host sets one configuration value itself,** so an operator can't turn `ReloadStaticAssetsAtRuntime` back on.
- **About 30 lines of our own** instead of one framework call. No package.

### Follow-ups

- Once this ADR is accepted, ADR-0012's status line becomes "Accepted, amended by ADR-0025", in the ADR and in the index.
- I6's second pull request (the image) checks what no test reads yet, a real publish's list of files:
  - the `container` job fails on a published route under `api/`, `bff/` or `_content/`;
  - the smoke test checks that `/` serves the SPA, that an `assets/` file is `immutable` and that `theme-init.js` is `no-cache`.

## Alternatives considered

| Option | Why not |
| --- | --- |
| `MapFallbackToFile("index.html")`, as ADR-0012 says | An unknown `/api` route got the page with a 200. It takes GET and HEAD only, so a POST, PUT or DELETE on any unknown path got 405 instead of 404 (measured). The SPA has no message for 405, and API clients get a misleading status. |
| `MapFallbackToFile` with a route constraint that leaves out `/api` and `/bff` | Routing checks the method before the constraint, so the 405s stayed (measured). The constraint also refuses the empty path, so `/` needed its own route. |
| A fallback endpoint that takes every method, serving `index.html` to GET and HEAD | A known route's wrong method got 404 instead of 405, such as `DELETE /api/v1/tenant/branding` on the real Host (measured). |
| A reverse proxy (nginx, Caddy) in front of the Host, serving the files | A second process: on-premise is a single container plus Postgres, and a new infrastructure service needs its own ADR (`CLAUDE.md` rule 7). The Host would still need the same page rule for deep links. |
| `UseSpa` from `Microsoft.AspNetCore.SpaServices.Extensions` (MIT, allowed by ADR-0015) | It sends every request that no endpoint matched to the page, so an unknown `/api` route gets `index.html`, and one the static files middleware refuses, such as a POST, throws: a 500 (its source, `SpaDefaultPageMiddleware`). It's also a package for what a dozen lines do (rule 7). |
