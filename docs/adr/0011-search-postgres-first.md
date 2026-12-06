# ADR-0011: Search: Postgres full-text first, pgvector later

- **Status:** Accepted
- **Date:** 2026-12-06
- **Related:** [ADR-0004](0004-postgresql-single-datastore.md), [ADR-0007](0007-authorization-scoped-rbac-positions.md), [ADR-0013](0013-ports-and-adapters-for-deployment-parity.md)

## Context

Users must find the right procedure quickly, in French, Creole or English. Results must
**respect permissions exactly**: showing a title you can't open is already a leak. Later we want
semantic search and "ask the procedures" (RAG). The prototype docs planned Meilisearch, which means another
service, plus syncing every permission change into it.

## Decision

**Implement search inside PostgreSQL: full-text search plus trigrams in Phase 2, hybrid
(full-text + pgvector) in Phase 6, all in module `Search` as a read-model projection.**

### Phase 2: full-text

- `search.entries` is a projection maintained by Search handlers from Documents integration events
  ([ADR-0010](0010-domain-events-outbox-wolverine.md)):
  `tenant_id, document_id, version_id, language, ref_code, title, body_text, tags[], type_id, unit_path (ltree), state, tsv`.
- One row per (document version, language), for effective versions plus open revisions (the latter visible only to their editors and approvers).
- **Language configurations:** `french`, `english`. **Haitian Creole has no Postgres dictionary**, so use `simple` plus `unaccent`.
  The weighted `tsvector` is title A, ref code and tags B, body C.
- Query: `websearch_to_tsquery` + `ts_rank_cd`, combined with `pg_trgm` similarity on title and ref code for typos and partial codes (`SOP-CR`).
- Facets: type, unit, status, tags, language.
- **The permission predicate runs in the same SQL** (visible unit paths + resource grants, [ADR-0007](0007-authorization-scoped-rbac-positions.md)) *before* ranking and paging.
- Attachment text (PdfPig / OpenXml extraction) is indexed as body text of the version.
- Admin command: rebuild the index per tenant.

### Phase 6: hybrid and semantic

- `search.chunks`: `entry_id, chunk_no, text, embedding vector(N)` with an HNSW index. Embeddings come through `IEmbeddingGenerator` ([ADR-0013](0013-ports-and-adapters-for-deployment-parity.md)).
- Hybrid query: full-text top-K and vector top-K, **both pre-filtered by tenant and permissions**, fused with Reciprocal Rank Fusion (k≈60).
- RAG answers cite chunks (document, version, section), and only from chunks the user may read.

### When to revisit

Move to a dedicated engine (OpenSearch/Meilisearch) only if p95 latency stays above ~300 ms or
the corpus goes past a few million chunks per instance. Permission syncing becomes the main design problem at that point.

## Consequences

### Positive

- Permission-exact results by construction. No sync lag on permission changes.
- Zero extra services on-prem. Backups include the index.
- One query language and one transaction model.

### Negative / costs

- Postgres FTS relevance is good, not great. Typo tolerance needs trigram tuning.
- No Creole stemming, so recall for inflected forms is lower. That's acceptable; Creole morphology is light.

## Alternatives considered

| Option | Why not |
| --- | --- |
| Meilisearch | Great UX, but an extra service plus ACL sync; tenant tokens don't model our scoped RBAC |
| Elasticsearch / OpenSearch | Heavy to run on-prem; same ACL sync issue |
| Dedicated vector DB (Qdrant, Weaviate) | pgvector is enough at our scale and keeps permission joins in SQL |
