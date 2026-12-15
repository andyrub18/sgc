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
  - it puts the realm roles into the ID token as `roles`, for the Phase 0 permission scaffold (task D4).
- **Client secret:** the file says `${SGC_WEB_CLIENT_SECRET}`, and Keycloak replaces it on import with that environment variable.
  The AppHost generates the value (parameter `sgc-web-client-secret`) and passes it to Keycloak, and to the Host from task D2 on.
  If the variable isn't set, Keycloak keeps the text `${SGC_WEB_CLIENT_SECRET}` as the secret. So import this file only through the AppHost.
- **Realm role `sgc-admin`:** every permission in Phase 0. Phase 1 replaces it with roles assigned in SGC ([ADR-0007](../../docs/adr/0007-authorization-scoped-rbac-positions.md)).
- **Users:** `admin@demo.test` (with `sgc-admin`), `author@demo.test`, `reader@demo.test` and `outsider@demo.test`. The README lists their development password.
  - Each has a fixed `id`, which Keycloak keeps on import and puts in its tokens as `sub` (Phase 1 task D1, [ADR-0027](../../docs/adr/0027-keycloak-sends-the-invitation.md)).
  - The Identity module's development seeder (`DevelopmentUsersSeeder`) adds the first three to the demo tenant before they sign in,
    keyed by the realm's issuer and those ids: a tenant's first users aren't invited by anyone.
  - `outsider@demo.test` is an account SGC never knows: from task D4, signing in with it is refused.
  - Changing an id means changing the seeder's list with it (`DevRealmTests` checks that they agree), and deleting both development volumes
    (README, "Generated secrets and data").
