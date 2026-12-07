# Third-party services

SGC runs these services as separate containers. They don't link with SGC's code, so their licenses don't apply to it
([ADR-0015](../docs/adr/0015-dependency-licensing-policy.md)). Add a row when a deployment gains a service, in the same pull request.

| Service | Image (local environment) | License | Used for |
| --- | --- | --- | --- |
| PostgreSQL 18 with pgvector | `pgvector/pgvector:0.8.7-pg18` | PostgreSQL License (both) | The database ([ADR-0004](../docs/adr/0004-postgresql-single-datastore.md)) |
| Keycloak | `quay.io/keycloak/keycloak:26.8.2` | Apache-2.0 | Sign-in, OpenID Connect ([ADR-0006](../docs/adr/0006-authentication-keycloak-oidc-bff.md)) |
| Mailpit | `axllent/mailpit:v1.34.1` | MIT | Catches outgoing email in local development only |

The images are the ones `backend/src/Sgc.AppHost/AppHost.cs` starts. On-premise and SaaS deployments list their own when they're added.
