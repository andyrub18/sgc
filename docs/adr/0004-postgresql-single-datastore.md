# ADR-0004: PostgreSQL as the single datastore

- **Status:** Accepted
- **Date:** 2026-12-06
- **Related:** [ADR-0005](0005-multi-tenancy-shared-database-rls.md), [ADR-0010](0010-domain-events-outbox-wolverine.md), [ADR-0011](0011-search-postgres-first.md)

## Context

Every extra stateful service (search engine, message broker, cache server, vector database) is
one more thing an on-premise customer must install, back up, secure and upgrade. Our needs are
relational data, hierarchies (org tree), JSON-ish configuration, full-text search, vector
search (later), durable messaging (outbox) and scheduled work. PostgreSQL covers all of them.

## Decision

**PostgreSQL 18** (17 minimum) is the only stateful dependency of the application.
(File bytes go to object storage via a port; see [ADR-0013](0013-ports-and-adapters-for-deployment-parity.md).)

- **Access:** EF Core 10 with Npgsql. Raw SQL (via EF or Dapper-style `SqlQuery`) is allowed for search and reporting queries.
- **Keys:** UUIDv7 generated in the application (`Guid.CreateVersion7()`), wrapped in strongly-typed IDs per aggregate.
  They sort by time (index-friendly), can't be guessed across tenants, and survive merges between instances.
- **Time:** `timestamptz` everywhere, stored in UTC. Code reads time from `TimeProvider`, never `DateTime.Now`.
- **Hierarchies:** the `ltree` extension for org-unit paths (fast "all descendants of X" queries).
- **Flexible data:** `jsonb` for tenant-defined custom fields, workflow definitions and settings, with JSON-schema validation in the application.
- **Schemas:** one Postgres schema per module ([ADR-0002](0002-modular-monolith-dotnet.md)). Migrations per module (EF Core migrations, one history table per schema).
- **Extensions enabled from Phase 0:** `ltree`, `pg_trgm`, `unaccent`, `vector` (pgvector, unused until Phase 6). The dev image is `pgvector/pgvector` at the matching Postgres major version.
- **Two database roles:** a *migrator* role (owns the schemas, runs DDL) and an *app* role (DML only, subject to row-level security).
- **Data Protection keys** and **Wolverine durable messages** also live in Postgres.

## Consequences

### Positive

- On-prem is "app plus Postgres". Backup is `pg_dump` plus the object store.
- Transactions span domain data, outbox messages and audit entries. Consistency comes for free.
- Search can join permissions in SQL ([ADR-0011](0011-search-postgres-first.md)).

### Negative / costs

- Postgres becomes the bottleneck for everything. That's acceptable at our scale; read replicas come later if needed.
- Extensions must be available on the customer's Postgres. Document it: managed services (RDS, Azure, Cloud SQL) support all four.

## Alternatives considered

| Option | Why not |
| --- | --- |
| SQL Server | Licensing cost for on-prem customers; weaker extension ecosystem (ltree, pgvector) |
| Postgres plus Meilisearch/Elasticsearch | Extra service plus permission syncing; see ADR-0011 |
| Postgres plus RabbitMQ | Extra service; Wolverine's Postgres transport covers our volume |
| Auto-increment integer IDs (prototype) | Guessable, leak volume, collide across instances |
