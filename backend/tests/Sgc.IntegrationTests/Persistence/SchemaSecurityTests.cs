using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.RealHost;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.Persistence;

/// <summary>
/// The schema that every module's migrations build keeps each tenant in its own rows (ADR-0005, tasks C3, H1, I2), read from Postgres' catalog:
/// <list type="bullet">
/// <item>every table with a <c>tenant_id</c> forces row-level security, with the <c>tenant_isolation</c> policy as <c>EnableTenantRls</c> writes it
/// and no other permissive one, since Postgres grants a row that any permissive policy allows;</item>
/// <item>nothing runs with <c>sgc_migrator</c>'s rights, which bypass row-level security: no view without <c>security_invoker</c>,
/// no materialized view that <c>sgc_app</c> can read, no <c>SECURITY DEFINER</c> function of <c>sgc_migrator</c>'s;</item>
/// <item>every module the Host uses has its migrations applied in its own schema, which <c>sgc_migrator</c> owns,
/// and <c>sgc_app</c> uses the schema but never touches its migrations history (Phase 1 task B1).</item>
/// </list>
/// </summary>
public sealed class SchemaSecurityTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string NotEnabled = "row-level security isn't enabled";
    private const string NotForced = "row-level security isn't forced, so the table's owner bypasses it";
    private const string NotIsolated = "no tenant_isolation policy as EnableTenantRls writes it: on app.tenant_id, for every command and every role";
    private const string Widened = "another permissive policy widens what tenant_isolation allows";

    // A table that EnableTenantRls secures, in a schema of its own: Postgres deparses its policy as it deparses every tenant_isolation policy,
    // so the scan compares each with it rather than with the SQL's text.
    private const string ReferenceSchema = "schema_security_reference";

    // The tenant_isolation predicate, for the canaries that change it.
    private const string Isolation = "tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid";

    private const string Migrator = "sgc_migrator"; // deploy/postgres/init/01-roles.sql

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryTenantTable_ForcesRowLevelSecurity_WithTheTenantIsolationPolicyAlone()
    {
        var database = await PrepareAsync();

        var tables = await TenantTablesAsync(database);

        Assert.Contains("audit.entries", tables.Keys); // the scan would pass vacuously if it found no table
        Assert.Contains("identity.users", tables.Keys);
        Assert.True(
            tables.Values.All(problem => problem is null),
            "Call migrationBuilder.EnableTenantRls(schema, table) in the migration that creates a tenant table, and add no other permissive policy:"
            + Environment.NewLine + string.Join(Environment.NewLine, tables.Where(table => table.Value is not null).Select(table => $"{table.Key}: {table.Value}")));
    }

    [Fact]
    public async Task NothingInTheSchema_RunsWithTheMigratorsRights()
    {
        var database = await PrepareAsync();

        Assert.Empty(await MigratorRightsAsync(database));
    }

    // DatabaseMigrationTests shows what the migration service does with test modules; this checks that every real one went through it.
    // A module added to the Host is checked with no edit: its schema comes from its own Add<Name>Persistence.
    [Fact]
    public async Task EveryModule_HasItsMigrationsApplied_InASchemaOfTheMigrators_WhoseHistoryTheAppRoleCantTouch()
    {
        var database = await PrepareAsync();

        var schemas = new List<string>();
        foreach (var addPersistence in HostFactory.ModulePersistence())
        {
            var services = new ServiceCollection();
            addPersistence.Invoke(null, [services, new ConfigurationBuilder().Build()]);
            var schema = Assert.Single(services.Select(service => service.ImplementationInstance).OfType<IModuleMigration>()).Schema;
            schemas.Add(schema);

            // The schema is an identifier that AddModuleDbContext checked, never input.
            Assert.Equal(
                [(schema, Migrator, true, false)],
                await PostgresFixture.QueryAsync(
                    database.Superuser,
                    $"""
                    SELECT nspname,
                           pg_get_userbyid(nspowner),
                           has_schema_privilege('{DatabaseRoles.AppRole}', oid, 'USAGE'),
                           has_table_privilege('{DatabaseRoles.AppRole}', '{schema}.__ef_migrations_history', 'SELECT, INSERT, UPDATE, DELETE')
                    FROM pg_namespace
                    WHERE nspname = '{schema}'
                    """,
                    reader => (reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)),
                    Ct));
            Assert.Equal(
                MigrationIds(addPersistence.DeclaringType!.Assembly),
                await PostgresFixture.QueryAsync(
                    database.Superuser,
                    $"""SELECT migration_id FROM {schema}.__ef_migrations_history ORDER BY migration_id COLLATE "C" """,
                    reader => reader.GetString(0),
                    Ct));
        }

        Assert.Contains("organization", schemas); // the loop would pass vacuously if it found no module
    }

    // Each check reports what it forbids, so that a mistake in its SQL can't make it pass for good, and allows what EnableTenantRls writes.
    [Fact]
    public async Task TheChecks_ReportWhatTheyForbid()
    {
        var database = await PrepareAsync();
        await PostgresFixture.ExecuteAsync(
            database.Migrator,
            $"""
            CREATE SCHEMA canary;
            CREATE TABLE canary.secured (id int, tenant_id uuid);
            {EnableTenantRlsSql("canary", "secured")}
            CREATE TABLE canary.narrowed (id int, tenant_id uuid);
            {EnableTenantRlsSql("canary", "narrowed")}
            CREATE POLICY some_rows ON canary.narrowed AS RESTRICTIVE USING (id > 0);
            CREATE TABLE canary.without_rls (id int, tenant_id uuid);
            CREATE TABLE canary.not_forced (id int, tenant_id uuid);
            {EnableTenantRlsSql("canary", "not_forced")}
            ALTER TABLE canary.not_forced NO FORCE ROW LEVEL SECURITY;
            CREATE TABLE canary.widened (id int, tenant_id uuid);
            {EnableTenantRlsSql("canary", "widened")}
            CREATE POLICY everyone ON canary.widened USING (true);
            CREATE TABLE canary.loose (id int, tenant_id uuid);
            ALTER TABLE canary.loose ENABLE ROW LEVEL SECURITY;
            ALTER TABLE canary.loose FORCE ROW LEVEL SECURITY;
            CREATE POLICY {TenantRlsMigrationExtensions.PolicyName} ON canary.loose USING ({Isolation} OR true) WITH CHECK ({Isolation} OR true);
            CREATE TABLE canary.select_only (id int, tenant_id uuid);
            ALTER TABLE canary.select_only ENABLE ROW LEVEL SECURITY;
            ALTER TABLE canary.select_only FORCE ROW LEVEL SECURITY;
            CREATE POLICY {TenantRlsMigrationExtensions.PolicyName} ON canary.select_only FOR SELECT USING ({Isolation});
            CREATE TABLE canary.app_role_only (id int, tenant_id uuid);
            ALTER TABLE canary.app_role_only ENABLE ROW LEVEL SECURITY;
            ALTER TABLE canary.app_role_only FORCE ROW LEVEL SECURITY;
            CREATE POLICY {TenantRlsMigrationExtensions.PolicyName} ON canary.app_role_only TO {DatabaseRoles.AppRole} USING ({Isolation}) WITH CHECK ({Isolation});
            CREATE VIEW canary.as_owner AS SELECT id FROM audit.entries;
            CREATE VIEW canary.as_caller WITH (security_invoker = true) AS SELECT id FROM audit.entries;
            CREATE MATERIALIZED VIEW canary.snapshot AS SELECT id FROM audit.entries;
            CREATE FUNCTION canary.count_entries() RETURNS bigint LANGUAGE sql SECURITY DEFINER AS 'SELECT count(*) FROM audit.entries';
            """,
            Ct);

        var tables = await TenantTablesAsync(database);
        (string Table, string? Problem)[] expected =
        [
            ("canary.app_role_only", NotIsolated),
            ("canary.loose", NotIsolated),
            ("canary.narrowed", null), // a restrictive policy only narrows what tenant_isolation allows
            ("canary.not_forced", NotForced),
            ("canary.secured", null),
            ("canary.select_only", NotIsolated),
            ("canary.widened", Widened),
            ("canary.without_rls", NotEnabled),
        ];
        Assert.Equal(
            expected,
            tables.Where(table => table.Key.StartsWith("canary.", StringComparison.Ordinal))
                .Select(table => (table.Key, table.Value))
                .OrderBy(table => table.Key, StringComparer.Ordinal));
        Assert.Equal(
            ["function canary.count_entries", "materialized view canary.snapshot", "view canary.as_owner"],
            (await MigratorRightsAsync(database)).Order(StringComparer.Ordinal));
    }

    // A database that every module's migrations built, as the migration service builds it, with the reference table.
    private async Task<TestDatabase> PrepareAsync()
    {
        var database = await HostFactory.PrepareDatabaseAsync(roles);
        await PostgresFixture.ExecuteAsync(
            database.Migrator,
            $"""
            CREATE SCHEMA {ReferenceSchema};
            CREATE TABLE {ReferenceSchema}.tenant_table (tenant_id uuid);
            {EnableTenantRlsSql(ReferenceSchema, "tenant_table")}
            """,
            Ct);
        return database;
    }

    // A module has one DbContext (ModuleBoundaryTests), so every migration in its assembly is its context's: EF Core applies them in ordinal order.
    private static List<string> MigrationIds(Assembly module) =>
        [.. module.GetTypes().Select(type => type.GetCustomAttribute<MigrationAttribute>()?.Id).OfType<string>().Order(StringComparer.Ordinal)];

    // The SQL that EnableTenantRls adds to a migration.
    private static string EnableTenantRlsSql(string schema, string table)
    {
        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        migration.EnableTenantRls(schema, table);
        return string.Join(Environment.NewLine, migration.Operations.OfType<SqlOperation>().Select(operation => operation.Sql));
    }

    // Every table with a tenant_id column outside Postgres' own schemas, partitions included, with what's wrong with it, or null.
    // Without the reference policy, no table matches it, so every one is reported.
    private static async Task<Dictionary<string, string?>> TenantTablesAsync(TestDatabase database)
    {
        var rows = await PostgresFixture.QueryAsync(
            database.Superuser,
            $"""
            WITH reference AS (
                SELECT qual FROM pg_policies
                WHERE schemaname = '{ReferenceSchema}' AND tablename = 'tenant_table' AND policyname = '{TenantRlsMigrationExtensions.PolicyName}')
            SELECT n.nspname || '.' || c.relname,
                   c.relrowsecurity,
                   c.relforcerowsecurity,
                   EXISTS (SELECT FROM pg_policies p, reference r
                           WHERE p.schemaname = n.nspname AND p.tablename = c.relname AND p.policyname = '{TenantRlsMigrationExtensions.PolicyName}'
                             AND p.permissive = 'PERMISSIVE' AND p.cmd = 'ALL' AND p.roles = ARRAY['public']::name[]
                             AND p.qual = r.qual AND p.with_check = r.qual),
                   (SELECT count(*) FROM pg_policies p
                    WHERE p.schemaname = n.nspname AND p.tablename = c.relname AND p.permissive = 'PERMISSIVE'
                      AND p.policyname <> '{TenantRlsMigrationExtensions.PolicyName}')
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p') AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\_%' AND n.nspname <> '{ReferenceSchema}'
              AND EXISTS (SELECT FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
            """,
            reader => (Table: reader.GetString(0), Enabled: reader.GetBoolean(1), Forced: reader.GetBoolean(2), Isolated: reader.GetBoolean(3), Others: reader.GetInt64(4)),
            Ct);

        return rows.ToDictionary(
            row => row.Table,
            row => (row.Enabled, row.Forced, row.Isolated, row.Others) switch
            {
                (false, _, _, _) => NotEnabled,
                (_, false, _, _) => NotForced,
                (_, _, false, _) => NotIsolated,
                (_, _, _, > 0) => Widened,
                _ => (string?)null,
            },
            StringComparer.Ordinal);
    }

    // H1: what would read the tables with sgc_migrator's rights, which bypass row-level security, and show every tenant's rows to sgc_app.
    private static Task<List<string>> MigratorRightsAsync(TestDatabase database) =>
        PostgresFixture.QueryAsync(
            database.Superuser,
            $"""
            SELECT 'view ' || n.nspname || '.' || c.relname
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'v' AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\_%'
              AND NOT coalesce(c.reloptions, ARRAY[]::text[]) && ARRAY['security_invoker=true', 'security_invoker=on', 'security_invoker=1', 'security_invoker=yes']
            UNION ALL
            SELECT 'materialized view ' || n.nspname || '.' || c.relname
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind = 'm' AND has_table_privilege('{DatabaseRoles.AppRole}', c.oid, 'SELECT')
            UNION ALL
            SELECT 'function ' || n.nspname || '.' || p.proname
            FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE p.prosecdef AND p.proowner = 'sgc_migrator'::regrole -- deploy/postgres/init/01-roles.sql
            """,
            reader => reader.GetString(0),
            Ct);
}
