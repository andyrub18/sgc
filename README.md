# SGC

**Controlled procedures that people actually follow.**

SGC is a process and compliance hub for regulated organizations: banks, microfinance, insurance, health, NGOs and public agencies.
They write their procedures (SOPs, policies, forms), get them approved through their own hierarchy,
push them to the people who must apply them, and can prove all of it to an auditor.
The interface and the content work in French, Haitian Creole and English. It runs as SaaS or on-premise.

> [!IMPORTANT]
> **Rewrite in progress.** SGC is moving from a TypeScript prototype to a .NET backend with a React front end.
> It is not ready for use yet. The prototype is preserved at the tag [`prototype-ts`](https://github.com/andyrub18/sgc/tree/prototype-ts).
> Current work: [Phase 1, Organization and access](docs/phases/01-organization-and-access.md).

*SGC* is a working name ("Système de Gestion de Connaissance").

## What it does

The first release (Phases 0 to 4 of the [roadmap](#roadmap)) covers the whole life of a procedure:

- **Write:** typed, numbered documents from templates, with a rich-text editor and attachments.
  A procedure links to the forms it uses, and each link always opens the form's current version.
- **Approve:** workflows routed through the org chart, with deadlines, delegation and separation of duties. Reviewers see what changed.
- **Publish:** an effective date, and every version kept (draft, in review, approved, effective, superseded).
- **Distribute:** required reading assigned by position or department, one-click acknowledgements and reminders.
- **Review:** periodic review dates, with the owner reminded and escalation when overdue.
- **Prove:** every approval, publication and acknowledgement goes into a tamper-evident audit log you can verify and export.

### Built around three ideas

1. **Positions, not people.** Ownership, approvals and required reading attach to positions in the org chart.
   When someone leaves, their replacement takes over the position and inherits everything.
2. **Evidence by default.** If someone did it in SGC, it's already provable. Nobody fills in a register afterwards.
3. **Opinionated defaults, flexible configuration.** Industry template packs get an organization started quickly.
   Branding, structure, roles, document types, numbering, workflows and email templates are all configurable.

More in the [product vision](docs/vision.md).

## Roadmap

| Phase | Theme | Status |
| --- | --- | --- |
| 0 | Foundations: sign-in, tenancy, audit log, app shell, CI | In progress |
| 1 | Organization and access: org chart, positions, scoped roles, invitations | Planned |
| 2 | Documents: editor, attachments, linked forms, versions, diff, search | Planned |
| 3 | Approvals: stage workflows, inbox, email notifications, reminders | Planned |
| 4 | Distribution: required reading, acknowledgements, compliance dashboard | Planned |
| 5 | Enterprise: SAML and LDAP, API and webhooks, on-premise package | Planned |
| 6 | AI: hybrid search, answers with citations, drafting and translation help | Planned |

Each phase has a spec with its tasks and definition of done in [docs/phases](docs/phases/README.md).

## Architecture

- **Backend:** .NET 10 modular monolith. Each module owns its own database schema and talks to others only through public contracts.
- **Database:** PostgreSQL 18. Tenants share one database and are isolated by row-level security.
- **Sign-in:** Keycloak (OpenID Connect) behind a cookie-based backend-for-frontend, so no tokens are stored in the browser.
- **Messaging:** side effects (emails, audit entries, reactions between modules) go through a transactional outbox (Wolverine).
- **Front end:** React single-page app with Vite, TanStack Router, Query, Table and Form, Tailwind CSS and Paraglide for translations.
- **Local environment:** Aspire starts everything with one command.
- **Deployment:** one container plus PostgreSQL, the same for SaaS and on-premise. External services (storage, email, AI) sit behind adapters.

Every significant choice is recorded as an [architecture decision record](docs/adr/README.md).

## Getting started

Prerequisites:

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js](https://nodejs.org/) 24 or later
- [Docker](https://docs.docker.com/get-started/get-docker/) (or another container runtime that Aspire supports)

```bash
git clone https://github.com/andyrub18/sgc.git
cd sgc
dotnet tool restore
npm ci --prefix web
dotnet run --project backend/src/Sgc.AppHost
```

`dotnet tool restore` installs the pinned .NET tools: the EF Core CLI and the Aspire CLI the AppHost builds with.
The first run takes several minutes: it downloads Aspire's orchestrator and dashboard, and about 1.5 GB of container images.

This starts PostgreSQL, Keycloak, Mailpit (a local mail catcher), the API and the web app.
Open the Aspire dashboard link printed in the console, then the web app from there.
On Linux, the console may warn that the development certificate isn't fully trusted: that concerns command-line tools that use OpenSSL,
while browsers trust it, so the dashboard opens all the same. If your browser warns about the dashboard's certificate, run `dotnet dev-certs https --trust`.

The web app runs at `http://localhost:3000`, Vite's development server, which needs that port free: Keycloak accepts sign-ins only from there.
Vite forwards `/api/`, `/bff/`, `/signin-oidc` and `/signout-callback-oidc` to the API, so the browser sees one origin, as it does in production.
To run Vite alone (`npm run dev` in `web/`), set `SGC_HOST_URL` to the API's URL; without it, Vite forwards to `http://localhost:5180`,
the API's own `http` profile.

### Development accounts

Keycloak's development realm, `sgc-dev`, has four accounts. They all use the password `sgc-dev-2026`.
These accounts and their password are for local development only. Never reuse them anywhere else.

SGC knows the first three before they ever sign in: when the API starts, it adds them to the demo tenant as users,
keyed by the fixed ids that the realm file gives them. Nobody invites a tenant's first users.

| Account | What it can do |
| --- | --- |
| `admin@demo.test` | Everything: the API gives it the Tenant Admin role in the demo tenant when it starts, and never again once an administrator revokes it |
| `author@demo.test` | What every user can do: read the org chart and the branding, and manage their own account. An administrator gives it more by assigning it a role in SGC |
| `reader@demo.test` | What every user can do, like `author@demo.test` |
| `outsider@demo.test` | Nothing: an account SGC doesn't know, for checking that it can't sign in. Signing in with it lands on the landing page with a message, and SGC ends its Keycloak session, so another account can sign in. A database where it signed in before Phase 1 task D4 still has its user: delete `sgc-postgres-data` to see the refusal |

Keycloak sends its emails, such as password resets, to Mailpit. Open Mailpit from the dashboard to read them.

### Generated secrets and data

The first run also generates the database passwords, the Keycloak admin password (user `admin`), the secret of the Keycloak client `sgc-web`,
which the API uses to sign users in, and the secret of the client `sgc-admin-api`, whose service account the API uses to invite users.
The AppHost keeps them in its .NET user secrets, and the dashboard shows them under **Parameters**.
The data lives in the Docker volumes `sgc-postgres-data` and `sgc-keycloak-data`.
If you clear the user secrets, delete both volumes too: the database roles, the Keycloak admin and the client secrets stored there keep their old values.
Keycloak imports the realm (`deploy/keycloak/sgc-dev-realm.json`) only when the realm doesn't exist yet, so after that file changes, delete `sgc-keycloak-data`.
Phase 1 changed it again when it added the client `sgc-admin-api`: until you delete that volume, the realm has no such client and inviting a user fails.
It changed it once more for the invitation's text: until you delete that volume, the email has Keycloak's own words, and is in French for a user whose language is Haitian Creole.
If the change touches the accounts' ids, as Phase 1 did when it fixed them, delete `sgc-postgres-data` too: the database would keep
the users keyed on Keycloak's earlier ids beside the new ones, and the org chart's import would find two users for one address.
The API would then give Tenant Admin to neither of the two administrators, so `admin@demo.test` would only read.
To delete both, stop the AppHost, then run `docker volume rm sgc-postgres-data sgc-keycloak-data`.
Keycloak listens on `http://localhost:8180`.

### Everyday commands

| Task | Command |
| --- | --- |
| Build the backend | `dotnet build` (at the root, where `Sgc.slnx` is) |
| Test the backend (needs Docker) | `dotnet test` |
| Format the backend | `dotnet format` |
| Lint and format the web app | `npm run check` (in `web/`) |
| Test, type-check, build the web app | `npm test`, `npm run typecheck`, `npm run build` (in `web/`) |
| Check the web app's bundle budget | `npm run size` (in `web/`, after a build) |
| Regenerate the typed API client | `npm run api:gen` (in `web/`, after building the backend) |
| Check the packages' licenses | `npm run licenses` (in `web/`), and `node web/scripts/check-licenses.mjs nuget` after a restore |
| Run the exit demo in a browser | `npm run e2e` (in `web/`, with the AppHost running) |
| Build the container images | `docker build --target sgc-migrations -t sgc-migrations .`, then `docker build -t sgc .` |
| Smoke-test the images | `deploy/container/smoke-test.sh sgc sgc-migrations` (needs `curl` and `python3`) |

- `npm run typecheck` needs the translations that `npm test`, `npm run build` or `npm run dev` compile into `src/paraglide/`: on a fresh clone, run one of them first.
- The API client is generated from `backend/artifacts/openapi/v1.json`, which the backend build writes. After changing an endpoint, commit both files.
- The license check allows the licenses of [ADR-0015](docs/adr/0015-dependency-licensing-policy.md), and for development dependencies
  also those of [ADR-0026](docs/adr/0026-licenses-of-build-only-dependencies.md). Exceptions are listed in `deploy/license-waivers.json`.
- The exit demo's test uses Playwright's Chromium: install it once with `npx playwright install chromium --only-shell` (in `web/`).
  It resets the `admin@demo.test` account's preferences and puts the branding back, but its sign-ins stay in the audit log.
- The image build needs Docker Engine 25 or later, for the health check's start interval.

GitHub Actions (`.github/workflows/ci.yml`) runs these checks on every pull request, each job only for the areas the change touches.
The `ci` check, which `main` requires, passes when every job that ran passed.

## Repository layout

```text
Sgc.slnx   the .NET solution; its projects are in backend/
backend/   .NET projects: host, modules, shared kernel, tests
web/       React single-page app; messages/ holds the French, Haitian Creole and English strings
deploy/    Keycloak realm, PostgreSQL init scripts, the images' smoke test, license waivers, later Compose and Helm
Dockerfile the container images: sgc (the Host, with the web app) and sgc-migrations
docs/      product vision, architecture decisions, phase specs
```

## Documentation

- [Product vision](docs/vision.md): the problem, who it's for, the domain glossary, scope and business model.
- [Architecture decisions](docs/adr/README.md): what was decided, why, and the alternatives considered.
- [Phase specs](docs/phases/README.md): the backlog, one phase at a time.
- [UI guidelines](docs/UI.md): responsive layout, light and dark themes, design tokens, accessibility.
- [CLAUDE.md](CLAUDE.md) and [.claude/](.claude/): the conventions, rules, skills and review agents used when developing with Claude Code.

## Contact

Interested in SGC for your organization, a pilot, or a commercial license?
Write to Anderson Ruban at [andersonruban1281@gmail.com](mailto:andersonruban1281@gmail.com).

## Contributing

Outside contributions can't be accepted yet. They will be once a contributor license agreement is in place.
Until then, issues with questions, ideas and bug reports are welcome.

## License

Copyright (C) 2026 Anderson Ruban.

The SGC core is free software: you can redistribute it and/or modify it under the terms of the
GNU Affero General Public License as published by the Free Software Foundation, version 3 only (`AGPL-3.0-only`).
It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See [LICENSE](LICENSE) for the full text.

Enterprise features (SAML, LDAP and SCIM, the SaaS control plane, signed evidence packages, scheduled reports and AI)
will live in `ee/` folders (`backend/src/Ee/`, `web/src/ee/`) under a separate commercial license. None exist yet.
The reasoning is in [ADR-0016](docs/adr/0016-project-license-and-open-core.md).

For a commercial license, see [Contact](#contact).
