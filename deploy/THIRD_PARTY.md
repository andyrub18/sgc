# Third-party services

SGC runs these services as separate containers. They don't link with SGC's code, so their licenses don't apply to it
([ADR-0015](../docs/adr/0015-dependency-licensing-policy.md)). Add a row when a deployment gains a service, in the same pull request.

| Service | Image (local environment) | License | Used for |
| --- | --- | --- | --- |
| PostgreSQL 18 with pgvector | `pgvector/pgvector:0.8.7-pg18` | PostgreSQL License (both) | The database ([ADR-0004](../docs/adr/0004-postgresql-single-datastore.md)) |
| Keycloak | `quay.io/keycloak/keycloak:26.8.2` | Apache-2.0 | Sign-in, OpenID Connect ([ADR-0006](../docs/adr/0006-authentication-keycloak-oidc-bff.md)) |
| Mailpit | `axllent/mailpit:v1.34.1` | MIT | Catches outgoing email in local development only |

The images are the ones `backend/src/Sgc.AppHost/AppHost.cs` starts. On-premise and SaaS deployments list their own when they're added.

## Base images

SGC's own images (the root `Dockerfile`, task I6) contain their base image, so they ship it too.

| Image | Contents | License |
| --- | --- | --- |
| `mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra` | The .NET and ASP.NET Core runtimes, on Ubuntu 24.04's chiseled packages (glibc, libgcc, libstdc++, OpenSSL, CA certificates, ICU, and the time zones' data, tzdata) | MIT for .NET; each Ubuntu package under its own (ICU: the Unicode license; tzdata: public domain) |

The images that only build (`node:24.24.0-bookworm-slim` for the web app, the .NET SDK for the backend) aren't part of the result.
