-- The extensions an SGC database uses from Phase 0 (ADR-0004). The Postgres image runs this once, as its superuser, after 01-roles.sql.
-- sgc_migrator can't create them all itself (vector needs a superuser), so a production database gets them from its administrator too.

\set ON_ERROR_STOP on

CREATE EXTENSION IF NOT EXISTS ltree;    -- org-unit paths
CREATE EXTENSION IF NOT EXISTS pg_trgm;  -- fuzzy search
CREATE EXTENSION IF NOT EXISTS unaccent; -- accent-insensitive search (French, Haitian Creole)
CREATE EXTENSION IF NOT EXISTS vector;   -- pgvector, unused until Phase 6
