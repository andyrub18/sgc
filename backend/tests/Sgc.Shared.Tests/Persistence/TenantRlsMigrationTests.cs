using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Shared.Tests.Persistence;

public sealed class TenantRlsMigrationTests
{
    private const string Policy =
        "CREATE POLICY tenant_isolation ON documents.documents"
        + " USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)"
        + " WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);";

    [Fact]
    public void EnableTenantRls_EnablesAndForcesRowLevelSecurity_WithTheTenantPolicy()
    {
        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");

        migration.EnableTenantRls("documents", "documents");

        Assert.Equal(
            [
                "ALTER TABLE documents.documents ENABLE ROW LEVEL SECURITY;",
                "ALTER TABLE documents.documents FORCE ROW LEVEL SECURITY;",
                Policy,
            ],
            Sql(migration));
    }

    [Fact]
    public void DisableTenantRls_UndoesEnableTenantRls()
    {
        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");

        migration.DisableTenantRls("documents", "documents");

        Assert.Equal(
            [
                "DROP POLICY IF EXISTS tenant_isolation ON documents.documents;",
                "ALTER TABLE documents.documents NO FORCE ROW LEVEL SECURITY;",
                "ALTER TABLE documents.documents DISABLE ROW LEVEL SECURITY;",
            ],
            Sql(migration));
    }

    [Theory]
    [InlineData("Documents", "documents")]
    [InlineData("documents", "documents; DROP TABLE x")]
    [InlineData("documents", "")]
    public void EnableTenantRls_RejectsNamesThatAreNotLowercaseIdentifiers(string schema, string table)
    {
        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");

        Assert.ThrowsAny<ArgumentException>(() => migration.EnableTenantRls(schema, table));
        Assert.Empty(migration.Operations);
    }

    private static string[] Sql(MigrationBuilder migration) =>
        [.. migration.Operations.Cast<SqlOperation>().Select(operation => operation.Sql)];
}
