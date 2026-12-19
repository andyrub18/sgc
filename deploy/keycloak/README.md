# Keycloak realm imports

The AppHost mounts this folder into the Keycloak container (`/opt/keycloak/data/import`), and Keycloak imports every `<realm>-realm.json` file in it
when that realm doesn't exist yet.

Keycloak keeps its data in the `sgc-keycloak-data` volume, so a changed realm file is imported only after that volume is deleted.

## `sgc-dev-realm.json`: the development realm

Phase 0 task D1 ([ADR-0006](../../docs/adr/0006-authentication-keycloak-oidc-bff.md)). For local development only.

- **Sign-up is off.** Password reset is on: Keycloak sends the email to Mailpit (`mailpit:1025` on the Aspire network).
- **Login pages** are in French by default, with English. Keycloak has no Haitian Creole translation.
- **Client `sgc-web`** is the Host's confidential client:
  - it uses the authorization code flow with PKCE (`S256`) and nothing else (no implicit flow, password grant or service account);
  - it redirects only to `/signin-oidc` and `/signout-callback-oidc` on the development origins:
    - Vite at `http://localhost:3000`;
    - the Host at `https://localhost:7180` and `http://localhost:5180`;
  - it puts no role in its ID token, and the Host keeps no other token: SGC assigns its own roles ([ADR-0007](../../docs/adr/0007-authorization-scoped-rbac-positions.md), Phase 1 task C7).
  - its home URL (`baseUrl`) is the web app's origin, `http://localhost:3000/`: the invitation's email (Phase 1 task D3,
    [ADR-0027](../../docs/adr/0027-keycloak-sends-the-invitation.md)) names this client, so Keycloak's last page, once the password is chosen,
    links there to sign in. Another installation sets it to SGC's public origin, or that page has no link back.
- **Client secret:** the file says `${SGC_WEB_CLIENT_SECRET}`, and Keycloak replaces it on import with that environment variable.
  The AppHost generates the value (parameter `sgc-web-client-secret`) and passes it to Keycloak, and to the Host from task D2 on.
  If the variable isn't set, Keycloak keeps the text `${SGC_WEB_CLIENT_SECRET}` as the secret. So import this file only through the AppHost.
- **Client `sgc-admin-api`** is the service account the Host calls Keycloak's Admin API as, to invite users
  (Phase 1 task D2, [ADR-0027](../../docs/adr/0027-keycloak-sends-the-invitation.md)):
  - it's confidential, with a service account and no other flow (no browser, no password grant), and `fullScopeAllowed` off;
  - its service account holds the role `manage-users` of `realm-management` and nothing else, and the client has that role in its scope
    (`clientScopeMappings`): with `fullScopeAllowed` off, the Admin API counts only a role that both give, so without the mapping every call is a 403;
  - its default client scopes are `kc-admin-api` and `basic`, and no other. Since Keycloak 26.8.2 the Admin API takes only a token with the scope
    `kc-admin-api`, which adds the Admin API's URL as the token's audience: without it every call is a 401. Keep it out of the realm's default scopes,
    which would give that audience to every client. `basic` gives the token its subject; no profile, email or roles go in it;
  - its secret is `${SGC_ADMIN_API_CLIENT_SECRET}`, which the AppHost generates (parameter `sgc-admin-api-client-secret`) and passes to Keycloak
    and to the Host (`IdentityProvider:Admin:ClientSecret`). It's as sensitive as a realm administrator's password: `manage-users` can set any user's password.
    As for `sgc-web`, if the variable isn't set Keycloak keeps the text `${SGC_ADMIN_API_CLIENT_SECRET}` as the secret, which anyone can read in this file:
    import it only through the AppHost.
  - The integration tests' `IdentityProviderAdminTests` check what it may and may not do against the pinned image: run them when Keycloak's version changes.
- **No realm role of its own.** What each account can do comes from SGC: the Access module's development seeder gives `admin@demo.test` Tenant Admin
  in the demo tenant (Phase 1 task C7).
- **Users:** `admin@demo.test`, `author@demo.test`, `reader@demo.test` and `outsider@demo.test`. The README lists their development password.
  The file also lists `service-account-sgc-admin-api`, the client's service account, which nobody signs in with.
  - Each has a fixed `id`, which Keycloak keeps on import and puts in its tokens as `sub` (Phase 1 task D1, [ADR-0027](../../docs/adr/0027-keycloak-sends-the-invitation.md)).
  - The Identity module's development seeder (`DevelopmentUsersSeeder`) adds the first three to the demo tenant before they sign in,
    keyed by the realm's issuer and those ids: a tenant's first users aren't invited by anyone.
  - `outsider@demo.test` is an account SGC never knows: from task D4, signing in with it is refused.
  - Changing an id means changing the seeder's list with it (`DevRealmTests` checks that they agree), and deleting both development volumes
    (README, "Generated secrets and data").
