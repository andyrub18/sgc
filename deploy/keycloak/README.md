# Keycloak realm imports

The AppHost mounts this folder into the Keycloak container (`/opt/keycloak/data/import`), and Keycloak imports every `<realm>-realm.json` file in it
when that realm doesn't exist yet.

Keycloak keeps its data in the `sgc-keycloak-data` volume, so a changed realm file is imported only after that volume is deleted.

## `sgc-dev-realm.json`: the development realm

Phase 0 task D1 ([ADR-0006](../../docs/adr/0006-authentication-keycloak-oidc-bff.md)). For local development only.

- **Sign-up is off.** Password reset is on: Keycloak sends the email to Mailpit (`mailpit:1025` on the Aspire network).
- **Languages:** French by default, Haitian Creole and English. Keycloak has no Haitian Creole translation: its pages and its "forgot password" email
  are in French for a user whose language is Creole. The invitation's email is in the three languages (see below).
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

### The invitation's email

Keycloak sends the invitation (Phase 1 task D8, [ADR-0027](../../docs/adr/0027-keycloak-sends-the-invitation.md)), in the language of the user's `locale` attribute.
Its text is in the realm file, under `localizationTexts`, with the same keys in `fr`, `ht` and `en`:

| Key | What it is |
| --- | --- |
| `executeActionsSubject` | The subject. Keycloak gives it no value, so it can't name the organization |
| `executeActionsBody` | The email as plain text |
| `executeActionsBodyHtml` | The same text as HTML, which most mail programs show. Change both together |
| `locale_ht` | Haitian Creole's name in the list of languages on Keycloak's pages, which would show `ht` |

- **The values:** `{0}` is the link, `{1}` its lifetime in minutes, `{2}` the realm's display name (`displayName`), which an on-premise installation sets
  to the organization's name, and `{4}` its lifetime in words. `{3}` lists what the user has to do, in Keycloak's words, and SGC's text leaves it out.
- **An apostrophe is written twice** (`n''attendiez`): the texts are Java `MessageFormat` patterns, where a single one disappears and hides the values after it.
- **The lifetime in Creole** is a list of days that reads the minutes: `{1,choice,0#mwens pase yon jou|1440#1 jou|…|44640#plis pase 30 jou}`.
  Keycloak writes `{4}` with its own translations only, and ignores the realm's, so it would say "7 jours" in the Creole email.
  The list rounds down to whole days, so it never promises more time than the link has. It goes up to 30 days: SGC's default is 7 (`Identity:InvitationLifetime`).
- **A text replaces Keycloak's own everywhere:** any email of actions that an administrator sends from Keycloak's console has the invitation's words,
  and a key that Keycloak's pages use changes the pages too.
- **An installed realm keeps its texts:** Keycloak reads this file only to create the realm. In development, delete the volume (above).
  Elsewhere, a realm administrator changes them, since SGC's service account can't (ADR-0027).
- `DevRealmTests` checks the texts in the file, and `IdentityProviderAdminTests` the emails that Keycloak makes of them: run both after changing a text,
  and when Keycloak's version changes.
