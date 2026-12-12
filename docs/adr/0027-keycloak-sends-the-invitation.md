# ADR-0027: Keycloak sends the invitation, as its account set-up email

- **Status:** Accepted
- **Date:** 2026-12-12
- **Deciders:** Project owner
- **Related:** [ADR-0006](0006-authentication-keycloak-oidc-bff.md) (amended: the local user is found at sign-in, never created there),
  [ADR-0013](0013-ports-and-adapters-for-deployment-parity.md) (amended: a new port, and `IEmailSender` moves to Phase 3),
  [ADR-0010](0010-domain-events-outbox-wolverine.md), [ADR-0024](0024-endpoints-without-a-permission.md),
  [Phase 0](../phases/00-foundations.md) Follow-ups ("Phase 1, invitations: who may sign in"), Phase 1 (spec to be written)

## Context

- **ADR-0006** makes access invitation-only: "Users come from invitations (SGC creates the Keycloak user through the Admin API) or from federation",
  and a user "who isn't invited/active in SGC, is rejected". It also says that Keycloak owns credentials, the password policy and email verification.
  It doesn't say who sends the invitation, or how the invitee gets a password.
- **Phase 0 lets everyone in.** `SignInUser` creates a local `User` for every account Keycloak signs in (task D3).
- **The plan so far was an email sent by SGC.** Phase 0's scope lists "Invitations and emails sent by SGC (Phase 1)", and ADR-0013 plans `IEmailSender` for Phase 1.
  Composing an email belongs to the Notifications module (ADR-0013, rule 2), which Phase 3 needs for approval notifications. Phase 1 would need it for one email.
- **Three languages** ([vision §5](../vision.md#5-product-principles)). Keycloak ships French and English, not Haitian Creole. The dev realm supports `fr` and `en`.
- **On-premise parity.** Whatever Keycloak needs beyond its stock image (a theme, an extension) is one more thing each customer installs and each Keycloak upgrade can break.
- **What Keycloak can do** was checked on 2026-12-12 against Keycloak 26.8.2 with the dev realm and Mailpit:
  - **One email does it.** `PUT /admin/realms/{realm}/users/{id}/execute-actions-email` with `["VERIFY_EMAIL","UPDATE_PASSWORD"]` sends one email with one link.
    Opening it verifies the address and asks for a password, on Keycloak's pages. With `UPDATE_PASSWORD` alone, the address stays unverified.
  - **The link** lives as long as the `lifespan` asked for (7 days was accepted) and works once.
  - **Nothing returns the link.** The user resource of 26.8.2 has `execute-actions-email`, `reset-password-email` and `send-verify-email`. Each sends the email itself.
    A community extension adds an endpoint that returns the link instead.
  - **Links can't be revoked one by one.** They stop working when the user is deleted, and are refused while the user is disabled or after the user's email changes.
    Signing the user out (`POST …/logout`) doesn't touch them. An older unused link still sets a new password after the account was set up, until it expires.
  - **The user's id is known at creation.** `POST …/users` returns it in `Location`, and it's the `sub` of the user's tokens.
    That call ignores an `id` in its body. A realm imported through the Admin API keeps the ids its file gives.
  - **Haitian Creole needs no theme.** The realm accepts `ht` in `supportedLocales`, and realm localization texts (`localizationTexts` in the realm file) give the email's subject and body
    per language, replacing Keycloak's own. The check replaced the subject, both bodies and the actions' labels this way.
    The email comes in the language of the user's `locale` attribute. A key without a Creole text falls back to the realm's default language:
    the expiry read "7 jours" in the Creole email.
  - **The way back.** With `client_id` and no `redirect_uri`, Keycloak's last page links to the client's home URL. A `redirect_uri` must be one of the client's redirect URIs (400 otherwise).
    Setting the password doesn't sign the user in: no Keycloak session exists afterwards.
  - **Names.** A user created without a first and a last name is asked for them on Keycloak's page.
  - **A narrow service account works.** A client with only the `manage-users` role of `realm-management` creates, reads, disables, signs out and deletes users, and sends the email.
    It gets 403 on clients, roles, realm settings and localization texts, and on granting `realm-admin`. Keycloak 26.8 checks the Admin API's audience:
    without the client scope `kc-admin-api`, every call is a 401.

## Decision

**An invitation is Keycloak's account set-up email. SGC creates the user in Keycloak and in SGC, then asks Keycloak to send the email in the invitee's language.
Keycloak's pages verify the address and take the password. SGC sends no email of its own in Phase 1 and never handles a password.**

### Scope

- This decides for a realm that serves one tenant: on-premise, and every deployment before Phase 5, which all run with `Tenancy:Mode=Single`.
- **For SaaS, an invitation in each tenant's own branding is a requirement** (project owner, 2026-12-12): those organizations pay for the service.
  One realm shared by every tenant can't meet it with this decision. The ADR that chooses the SaaS realm strategy, after ADR-0006's spike and before Phase 5,
  must meet it, and amends this one for SaaS.

### The port

- `IIdentityProviderAdmin`, in the Identity module (ADR-0013): create a user, send the set-up email, enable or disable a user, end a user's sessions.
- One adapter, for Keycloak's Admin REST API, with `HttpClient`. No package.
- The Host calls it as the realm's client `sgc-admin-api`: confidential, service account only, no browser flow, `fullScopeAllowed` off,
  the role `manage-users` of `realm-management` and nothing else, and the client scope `kc-admin-api`.
  Its secret is configuration (`IdentityProvider:Admin:ClientSecret`), checked at startup. In development the AppHost generates it, as it does for `sgc-web`.

### Inviting a user

1. An administrator gives an email, a first name, a last name and a language (the tenant's default if none).
2. SGC creates the Keycloak user: the email as username, the names, the `locale` attribute, `emailVerified: false`, `requiredActions: ["UPDATE_PASSWORD"]`, no credential.
   When Keycloak already has a user with that email (an earlier attempt that failed halfway), the invitation uses that user.
3. SGC saves the local `User` with the status `Invited`, keyed by the provider's issuer and the id Keycloak returned, and raises `UserInvited` (an audit fact) in the same transaction.
4. A handler of `UserInvited` asks Keycloak to send the email (ADR-0010): `["VERIFY_EMAIL","UPDATE_PASSWORD"]`, `client_id=sgc-web`, no `redirect_uri`,
   and a lifespan of 7 days by default (`Identity:InvitationLifetime`). A Keycloak or SMTP outage delays the email. It doesn't fail the invitation.
5. The invitee opens the link, chooses a password, and follows Keycloak's link back to SGC's landing page: `sgc-web`'s home URL is SGC's public origin.
   The client's redirect URIs don't change.

- **Sending again** sends a new link. Earlier links stay valid until they expire.
- **Withdrawing an invitation is deactivating the user:** Keycloak refuses the links of a disabled user. No user is deleted, so the audit log's references stay valid.
  Reactivating the user makes their unexpired links work again.

### Who may sign in

- `SignInUser` finds the user by (issuer, subject) and no longer creates one. This replaces the upsert of ADR-0006.
- An `Invited` user becomes `Active` at their first sign-in. A `Deactivated` user is refused, as today.
- A user Keycloak signs in but SGC doesn't know is refused: the browser lands on `/?error=identity.user.not_invited`, without a session.
- **A tenant's first users aren't invited by anyone.** In development, the realm file gives its accounts fixed ids, and Identity's seeder creates their local users.
  Outside development, the step that creates the tenant names its first administrator (Phase 0 Follow-ups, "creating the one tenant outside Development").

### The email's text

- The realm carries the texts in `fr`, `ht` and `en`, as localization texts in `deploy/keycloak/sgc-dev-realm.json`: the subject, the text and HTML bodies,
  the two actions' labels, and for `ht` the units of the expiry ("7 jou"), whose keys the check didn't try. `supportedLocales` gains `ht`. No theme files.
- A test checks that the three languages have the same keys, as `messages.test.ts` does for the web app. Drafted Creole texts are listed for review like any other (`CLAUDE.md`, rule 6).

### What waits

- `IEmailSender`, its SMTP adapter and the Notifications module come in Phase 3, with the first email SGC composes itself. ADR-0013's table says Phase 1.
- **The invitation stays Keycloak's after Phase 3.** An email sender doesn't change who can make the link: only Keycloak can.
  An email in the tenant's look, sent by SGC, would also lead to Keycloak's pages, which the same theme brands (see Consequences).

## Consequences

### Positive

- One email, and one place that handles passwords. Keycloak's password policy and later MFA apply without code in SGC.
- No endpoint without a session, so ADR-0024's list doesn't grow. No token of SGC's own to store, expire or rate-limit.
- No new package, no Notifications module and no ICU image in Phase 1. The invitation still comes in French, Haitian Creole or English.
- SGC knows the user's subject from the invitation on. It never matches a sign-in to a user by email (ADR-0006).
- It works with the stock Keycloak image, so on-premise gets nothing more to install.

### Negative / costs

- **The email is only partly the tenant's.**
  - On-premise, the realm serves one tenant: the operator sets the realm's display name to the organization's, and the email names it (the check's email named the realm).
  - The logo, the colors and the layout are Keycloak's until the Keycloak theme (Phase 5), which brands the email and Keycloak's pages together.
  - Neither follows SGC's branding settings. Both are set at installation: the service account can't change the realm (403 in the check).
  - In SaaS, where one realm serves every tenant, the email can't name the tenant at all.
- **Keycloak's pages aren't in Creole.** An invitee whose language is `ht` reads the email in Creole, then pages in French, until the theme.
- **The text serves every "execute actions" email.** An administrator who triggers one from Keycloak's console sends the invitation's wording.
- **A third place holds user-facing text,** after `web/messages` and the backend's resources. Keycloak imports a realm file only when the realm doesn't exist,
  and the service account can't change the texts (403), so an installed realm gets new texts through a deployment step.
- **A link can't be withdrawn alone.** An unused link sets a new password until it expires, even after the account was set up.
  The exposure is the mailbox, as with "Forgot password", which the realm allows.
- **The service account is powerful.** `manage-users` can set any user's password and delete any user of the realm. Its secret is as sensitive as an administrator's.
- **Two systems, no shared transaction.** A failure between steps 2 and 3 leaves a Keycloak user that SGC doesn't know, who can't sign in to SGC. Inviting again reuses it.
- **A retry can send the email twice.** Both links work.
- **Signing in takes one more step.** After choosing a password, the invitee clicks *Sign in* and types it.
- **Inviting is tied to Keycloak.** ADR-0006's "any OIDC provider works with configuration only" holds for signing in. Another provider needs its own adapter of the port.
- **Two SMTP configurations from Phase 3 on:** Keycloak's for identity emails, SGC's for its own.

### Follow-ups

- [x] On acceptance: the status lines of ADR-0006 and ADR-0013 say "amended by ADR-0027".
- [ ] Phase 1 spec: the port and its contract tests against a real Keycloak (ADR-0013, rule 5), which also guard the `kc-admin-api` audience check at each Keycloak upgrade.
- [ ] Phase 1 spec: update `.claude/rules/backend.md` (Authentication) and the README's development accounts.
- [ ] Phase 5, Keycloak theme: the invitation in the tenant's look, and Keycloak's pages in Creole.
- [ ] Phase 4 spec: decide whether the pilot needs that theme before Phase 5. The sign-in page, the password page and the invitation get the organization's look together.
- [ ] Before Phase 5, a new ADR for SaaS, after ADR-0006's spike. It chooses the realm strategy and, with it, how each tenant's invitation and sign-in pages
  carry its branding (see Scope). The options to weigh: a realm per tenant, where this decision holds as it is; one realm with Keycloak Organizations;
  or SGC sending the email and hosting the password page, which this ADR rejected for a single tenant.
  The same ADR narrows the service account, which is too broad for a realm shared by every tenant (Keycloak's fine-grained admin permissions are an option).
- [ ] Phase 5, federation: a user the directory already knows needs no set-up email.
- [ ] Deploy work: Keycloak builds the link from the URL it was called on (seen in the check). Set its public hostname, so that the link is right whatever URL the Host uses to reach Keycloak.

## Alternatives considered

| Option | Why not |
| --- | --- |
| SGC sends the email and hosts the page where the invitee sets a password (through the Admin API's `reset-password`) | SGC would handle passwords, which ADR-0006 gives to Keycloak. It needs an endpoint without a session that changes tenant data, which ADR-0024 forbids, plus its own tokens, expiry and rate limiting. It also brings the Notifications module, MailKit (MIT, allowed by ADR-0015) and the ICU image into Phase 1, for one email |
| SGC's email carries Keycloak's link, through a Keycloak extension that returns it | Stock Keycloak 26.8.2 has no such endpoint. An extension is a JAR to build into Keycloak's image, install on-premise and check again at every Keycloak upgrade. Its license wasn't checked |
| Two emails: SGC's invitation, then Keycloak's "Forgot password" | Two emails and an extra page for every new user, who must guess that a new account starts with "forgot password" |
| Keycloak Organizations' own invitation | Organizations is the SaaS option that ADR-0006 leaves to a spike before Phase 5, and an on-premise realm has none. Not tested here. If the invitee registers the account themselves, as its documentation is understood to say, SGC wouldn't know the subject when it invites and would have to match by email at the first sign-in |
| Keep creating a user for every account Keycloak signs in | ADR-0006 makes access invitation-only, and administrators would manage users in Keycloak's console |
