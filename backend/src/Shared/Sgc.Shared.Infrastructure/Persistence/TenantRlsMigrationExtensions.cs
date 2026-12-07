using Microsoft.EntityFrameworkCore.Migrations;

namespace Sgc.Shared.Infrastructure.Persistence;

/// <summary>Row-level security for tenant-owned tables (ADR-0005, layer 2).</summary>
public static class TenantRlsMigrationExtensions
{
    /// <summary>The policy every tenant-owned table gets.</summary>
    public const string PolicyName = "tenant_isolation";

    /// <summary>The session setting that holds the current tenant, set on each connection by the application.</summary>
    public const string TenantSetting = "app.tenant_id";

    // An unset or empty setting gives NULL, which equals no tenant_id: the policy fails closed.
    private const string CurrentTenant = $"NULLIF(current_setting('{TenantSetting}', true), '')::uuid";

    /// <summary>
    /// Enables and forces row-level security on a table with a <c>tenant_id</c> column, and adds the
    /// <see cref="PolicyName"/> policy: rows are visible and writable only for the tenant in <see cref="TenantSetting"/>.
    /// Call it in the migration that creates the table.
    /// </summary>
    /// <param name="migrationBuilder">The migration.</param>
    /// <param name="schema">The module's schema.</param>
    /// <param name="table">The table, in snake_case.</param>
    public static MigrationBuilder EnableTenantRls(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        var name = QualifiedName(migrationBuilder, schema, table);

        migrationBuilder.Sql($"ALTER TABLE {name} ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql($"ALTER TABLE {name} FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql(
            $"CREATE POLICY {PolicyName} ON {name} USING (tenant_id = {CurrentTenant}) WITH CHECK (tenant_id = {CurrentTenant});");
        return migrationBuilder;
    }

    /// <summary>Undoes <see cref="EnableTenantRls"/>, for the <c>Down</c> of a migration that enabled it on an existing table.</summary>
    /// <param name="migrationBuilder">The migration.</param>
    /// <param name="schema">The module's schema.</param>
    /// <param name="table">The table, in snake_case.</param>
    public static MigrationBuilder DisableTenantRls(this MigrationBuilder migrationBuilder, string schema, string table)
    {
        var name = QualifiedName(migrationBuilder, schema, table);

        migrationBuilder.Sql($"DROP POLICY IF EXISTS {PolicyName} ON {name};");
        migrationBuilder.Sql($"ALTER TABLE {name} NO FORCE ROW LEVEL SECURITY;");
        migrationBuilder.Sql($"ALTER TABLE {name} DISABLE ROW LEVEL SECURITY;");
        return migrationBuilder;
    }

    private static string QualifiedName(MigrationBuilder migrationBuilder, string schema, string table)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        ModuleDbContextRegistration.ThrowIfInvalidIdentifier(schema, nameof(schema));
        ModuleDbContextRegistration.ThrowIfInvalidIdentifier(table, nameof(table));
        return $"{schema}.{table}";
    }
}
