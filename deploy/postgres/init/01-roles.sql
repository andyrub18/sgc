-- The two roles of an SGC database (ADR-0005). The Postgres image runs this once, as its superuser, when it creates an empty data volume.
-- The AppHost (Phase 0 task H1) generates both passwords and passes them in SGC_MIGRATOR_PASSWORD and SGC_APP_PASSWORD.
-- A production database gets the same roles from its administrator: this script is the reference for what they need.

\set ON_ERROR_STOP on
\set migrator_password ''
\set app_password ''
\getenv migrator_password SGC_MIGRATOR_PASSWORD
\getenv app_password SGC_APP_PASSWORD

-- Fail, and so stop the container, rather than create a role without a password.
SELECT :'migrator_password' = '' OR :'app_password' = '' AS password_missing \gset
\if :password_missing
  DO $$ BEGIN RAISE EXCEPTION 'SGC_MIGRATOR_PASSWORD and SGC_APP_PASSWORD must both be set.'; END $$;
\endif

-- Runs the migrations and owns every table it creates. BYPASSRLS: a data migration is system work across all tenants,
-- and under forced row-level security it would otherwise see no tenant rows. This role never serves a request.
CREATE ROLE sgc_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE BYPASSRLS PASSWORD :'migrator_password';
GRANT CREATE ON DATABASE :"DBNAME" TO sgc_migrator;

-- The Host's role: reads and writes rows, owns nothing, and is always subject to row-level security.
-- The migration service grants it access to each schema it creates.
CREATE ROLE sgc_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS PASSWORD :'app_password';
