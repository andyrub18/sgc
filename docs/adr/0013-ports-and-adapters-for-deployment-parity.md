# ADR-0013: Ports and adapters for on-prem / SaaS parity

- **Status:** Accepted, amended by [ADR-0027](0027-keycloak-sends-the-invitation.md) (a port for the identity provider's admin API, and `IEmailSender` in Phase 3)
- **Date:** 2026-12-06
- **Related:** [ADR-0004](0004-postgresql-single-datastore.md), [ADR-0011](0011-search-postgres-first.md), [ADR-0015](0015-dependency-licensing-policy.md), [vision §5](../vision.md#5-product-principles)

## Context

The same build must run in our SaaS (cloud services available) and in a customer's datacenter
(often no cloud, sometimes no internet egress). Files, email, malware scanning, document
conversion and AI all have different "best" implementations per environment.
Principle: *on-prem is not second class.*

## Decision

**Every external capability is a port (an interface in `Sgc.Shared.Infrastructure` or the owning
module) with at least one adapter that works fully on-premise. The adapter is chosen by
configuration, validated at startup.**

| Port | On-prem / dev adapter | SaaS adapter(s) | Phase |
| --- | --- | --- | --- |
| `IFileStorage` | S3-compatible self-hosted store, or `LocalDiskFileStorage` for small installs | AWS S3, Cloudflare R2, Azure Blob (via S3 or a native adapter) | 2 |
| `IMalwareScanner` | ClamAV (`clamd` over TCP) | ClamAV container | 2 |
| `IEmailSender` (transport only) | SMTP via MailKit (any relay); Mailpit in dev | SMTP relay, or an API adapter (Resend, Amazon SES) | 1 |
| `ITextExtractor` | In-process: PdfPig (PDF), DocumentFormat.OpenXml (DOCX) | same | 2 |
| `IDocumentConverter` (DOCX → PDF preview) | Gotenberg container (optional) | same | 2 |
| `IChatClient`, `IEmbeddingGenerator` (Microsoft.Extensions.AI) | OpenAI-compatible local endpoint (Ollama, vLLM), or **disabled** | Hosted providers, per-tenant bring-your-own-key | 6 |

### Rules

1. Business modules depend on **ports only**. Adapters live in infrastructure and are registered by configuration
   (`Storage:Provider`, `Email:Transport`, `Ai:Provider`…) with `ValidateOnStart()`.
2. **Composition stays out of transports.** For example, email templating (Liquid via Fluid), localization and branding live in the
   Notifications module. `IEmailSender` only delivers a finished message.
3. **Files:**
   - Uploads stream **through the API** by default. That works everywhere, and the file is scanned *before* it's accepted
     (status `Quarantined → Clean | Rejected`).
   - Presigned downloads are optional, used when the object store is reachable by browsers.
   - Keys look like `{tenantId}/{module}/{yyyy}/{mm}/{fileId}`. Content is SHA-256 hashed. Per-tenant quotas apply.
4. **AI is optional per tenant** and off by default. Tenant data is never used for training. Prompts and responses are logged
   (with redaction) for that tenant's audit only.
5. Each adapter has a **contract test suite** run against a real container with Testcontainers.

### Object store note

MinIO's community edition changed its distribution model in 2025. The on-prem default store is chosen at
Phase 2 among S3-compatible candidates (e.g. SeaweedFS (Apache-2.0), Garage (AGPL-3.0, separate process), MinIO).
The code only speaks the S3 API (`AWSSDK.S3`), so this choice is reversible.

## Consequences

### Positive

- One codebase, both editions. On-prem customers get every feature. Cloud services are an optimization.
- Adapters are easy to test and replace. The design shows the hexagonal approach clearly (portfolio value).

### Negative / costs

- More interfaces and configuration surface, to be documented per edition in `deploy/`.
- Lowest-common-denominator risk: adapter-specific features (e.g. S3 object lock) need capability flags.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Cloud-native SDKs directly in modules | Locks on-prem out, or forks the code |
| Separate on-prem build | Two products to maintain |
