# ADR-0021: The session cookie keeps the ID token, for sign-out

- **Status:** Accepted
- **Date:** 2026-12-08
- **Deciders:** Project owner
- **Related:** [ADR-0006](0006-authentication-keycloak-oidc-bff.md) (amended: what the cookie stores), [ADR-0020](0020-data-protection-keys-global-table.md),
  [Phase 0](../phases/00-foundations.md) task D2

## Context

- **ADR-0006** keeps the session in an encrypted cookie and no tokens in the browser. It says: "The host doesn't forward user tokens anywhere in the MVP,
  so access/refresh tokens are **not stored** in the cookie. If that changes, use a server-side ticket store."
  It also says that `POST /bff/logout` "also ends the Keycloak session".
- **Ending the Keycloak session** goes through Keycloak's end-session endpoint (OpenID Connect RP-Initiated Logout).
  Without an `id_token_hint`, Keycloak doesn't know which session the request is about, so it asks first, on its own page:
  "Êtes-vous sûr de vouloir vous déconnecter ?" (checked in task D1). The user must click once more, on a page that doesn't look like SGC (the Keycloak theme is Phase 5).
- **A user who closes that page stays signed in at Keycloak.** The next *Sign in* on that browser then goes straight through without a password.
- **ASP.NET Core's OpenID Connect handler** sends `id_token_hint` when the cookie's authentication ticket holds the ID token (its `id_token` property).
  `SaveTokens = true` stores every token there, the access and refresh tokens included.
- **Keycloak accepts an expired ID token as the hint**, as RP-Initiated Logout 1.0 recommends. This was checked on 2026-12-08 with Keycloak 26.8.2: a token 10 seconds past its expiry
  ended the session and redirected at once, with no page. So the token from sign-in still works hours later, while the cookie lives (up to 12 hours), even though
  Keycloak's ID tokens expire after 5 minutes.

## Decision

**The session cookie keeps the ID token from sign-in, and no other token, so that sign-out sends it to Keycloak as `id_token_hint`.**

- `SaveTokens` stays `false`. At sign-in, the Host stores only the raw ID token in the ticket's properties, under the name `id_token` (`AuthenticationProperties.StoreTokens`),
  where the handler's sign-out reads it.
- **The access token and the refresh token are never stored.** ADR-0006's rule still holds for them, including "use a server-side ticket store" if the Host ever has to keep them.
- The ID token is used for sign-out only. The Host doesn't read claims from it after sign-in, doesn't authorize with it and doesn't refresh it.
- The cookie stays `HttpOnly`, `Secure` and encrypted with the Data Protection keys (ADR-0020). Scripts in the page can't read it.
- `POST /bff/logout` signs out of the cookie and of OpenID Connect, and returns Keycloak's end-session URL with the token as `id_token_hint`.
  The SPA navigates there, which is the one time the token reaches the browser. Keycloak ends its session and redirects to `/signout-callback-oidc` without asking.
- When the provider's metadata can't be read, or it has no end-session endpoint, `POST /bff/logout` still deletes the cookie and returns `/`.
  The Keycloak session then lasts until its own timeout.

## Consequences

### Positive

- One click signs out of SGC and of Keycloak, without a page in Keycloak's look.
- No user leaves a Keycloak session behind by closing a confirmation page, which matters on a shared computer.
- No new table or store. It works the same on-premise and in SaaS, and with any provider that implements RP-Initiated Logout.

### Negative / costs

- **The cookie is bigger,** by the ID token: about 1 KB in development, more with each claim a mapper adds. It's encrypted, then encoded as base64, which adds about a third.
  ASP.NET Core splits a cookie above about 4 KB into chunks, so each request carries more headers. Keep the ID token lean: add claims to it only when sign-in needs them.
- **Whoever can decrypt a cookie also gets the user's ID token.** That takes the Data Protection keys (ADR-0020's risk). The ID token is a signed statement for the client `sgc-web`,
  not an API credential: Keycloak's APIs, its userinfo endpoint included, need an access token. It holds the user's email and name, which the cookie's claims already hold.
- **The token reaches the page once, at sign-out,** in the end-session URL's query string:
  - A script running in SGC's page (an XSS) could call `POST /bff/logout` and read it. That ends the session, and the token isn't an API credential (above):
    the script gets the user's name and email, which it can already read from `GET /bff/user`, and the session ids.
  - The URL can stay in the browser's history, and in the access logs of Keycloak or of a proxy in front of it. On a shared computer,
    the next user could read the previous user's name and email in the history, once that session is over.
- **It relies on the provider accepting an expired hint.** Keycloak does (checked above). With a provider that doesn't, sign-out falls back to that provider's confirmation page.
  SGC talks only to Keycloak, which also brokers external providers (ADR-0006), so this doesn't change in Phase 5.

### Follow-ups

- Task D2 implements it, with a test that the ticket holds `id_token` and no `access_token` or `refresh_token`.
- To keep the token out of the history and the logs, the SPA can submit the end-session request as a form POST, which RP-Initiated Logout requires providers to accept:
  `POST /bff/logout` would return the endpoint and its parameters instead of a URL. Decide before task G9 builds sign-out in the web app.
- Once this ADR is accepted, ADR-0006's status line becomes "Accepted, amended by ADR-0021".

## Alternatives considered

| Option | Why not |
| --- | --- |
| Accept Keycloak's confirmation page (ADR-0006 as written) | An extra click on every sign-out, on a page that doesn't look like SGC. A user who closes it stays signed in at Keycloak, and the next sign-in on that browser needs no password. |
| Sign out of SGC only, and leave the Keycloak session | Same silent sign-in on a shared computer, and ADR-0006 asks that sign-out also ends the Keycloak session. |
| A server-side ticket store (the cookie holds a session id, the ticket and its ID token live in Postgres) | A new table, its cleanup, and a database read on every request, for one value that only sign-out uses. ADR-0006 keeps it for when the Host has to hold access or refresh tokens. |
| The Host ends the Keycloak session itself through Keycloak's Admin API | It needs an admin service account that can end any session in the realm, and the cookie would still have to keep the Keycloak session id. |
