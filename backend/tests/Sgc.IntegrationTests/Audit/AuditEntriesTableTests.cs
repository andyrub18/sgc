using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Audit;

/// <summary>
/// Task F1 (ADR-0014): <c>audit.entries</c>, which the Host may only append to and read, each tenant its own entries.
/// A trigger refuses any change, even from the table's owner.
/// </summary>
/// <remarks>
/// On <see cref="RolesDatabase"/>, with the migration applied as the migration service applies it: as <c>sgc_migrator</c>, after the default privileges.
/// The other integration tests create their tables as the superuser and then grant <c>ON ALL TABLES</c> to <c>sgc_app</c>, which would hide a missing <c>REVOKE</c>.
/// </remarks>
public sealed class AuditEntriesTableTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string NoPreviousHash = "decode(repeat('00', 32), 'hex')";

    private static readonly TenantId _tenantA = TenantId.New();
    private static readonly TenantId _tenantB = TenantId.New();

    private static readonly string[] _changes =
        ["UPDATE audit.entries SET action = 'tests.entry.changed'", "DELETE FROM audit.entries", "TRUNCATE audit.entries"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAppRole_MayOnlyAppendEntriesAndReadThem()
    {
        var database = await MigratedDatabaseAsync();

        Assert.Equal(["INSERT", "SELECT"], await AppRolePrivilegesAsync(database));

        await ExecuteAsync(database.App, _tenantA, InsertEntry(_tenantA, seq: 1));
        foreach (var change in _changes)
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.App, _tenantA, change));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }

        Assert.Equal(1, await CountAsync(database.App, _tenantA));
    }

    [Fact]
    public async Task TheRightsStayTakenBack_WhenTheMigrationServiceRunsAgain()
    {
        var database = await MigratedDatabaseAsync();

        await MigrateAsync(database); // the next start

        Assert.Equal(["INSERT", "SELECT"], await AppRolePrivilegesAsync(database));
    }

    [Fact]
    public async Task TheTriggers_RefuseToChangeOrRemoveAnEntry_EvenForTheOwner()
    {
        var database = await MigratedDatabaseAsync();
        await PostgresFixture.ExecuteAsync(database.Migrator, InsertEntry(_tenantA, seq: 1), Ct); // the owner bypasses row-level security

        foreach (var change in _changes)
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(database.Migrator, change, Ct));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
            Assert.StartsWith("audit.entries is append-only", refused.MessageText, StringComparison.Ordinal);
        }

        Assert.Equal(
            ["tests.entry.added"],
            await PostgresFixture.QueryAsync(database.Migrator, "SELECT action FROM audit.entries", reader => reader.GetString(0), Ct));

        // backend.md: no SECURITY DEFINER function, since its owner bypasses row-level security.
        Assert.Equal(
            [false],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT prosecdef FROM pg_proc WHERE oid = 'audit.reject_entry_change()'::regprocedure",
                reader => reader.GetBoolean(0),
                Ct));
    }

    [Fact]
    public async Task RowLevelSecurity_KeepsEachTenantsEntriesToItself()
    {
        var database = await MigratedDatabaseAsync();

        Assert.Equal(
            [(true, true)],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT relrowsecurity, relforcerowsecurity FROM pg_class WHERE oid = 'audit.entries'::regclass",
                reader => (reader.GetBoolean(0), reader.GetBoolean(1)),
                Ct));
        Assert.Equal(
            [TenantRlsMigrationExtensions.PolicyName],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT policyname::text FROM pg_policies WHERE schemaname = 'audit' AND tablename = 'entries'",
                reader => reader.GetString(0),
                Ct));

        await ExecuteAsync(database.App, _tenantA, InsertEntry(_tenantA, seq: 1));
        await ExecuteAsync(database.App, _tenantB, InsertEntry(_tenantB, seq: 1));

        Assert.Equal(1, await CountAsync(database.App, _tenantA));
        Assert.Equal(1, await CountAsync(database.App, _tenantB));
        Assert.Equal(0, await CountAsync(database.App, tenant: null));

        // The policy's WITH CHECK: an entry for a tenant other than the connection's.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database.App, _tenantA, InsertEntry(_tenantB, seq: 2)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task EachPositionInATenantsChain_IsTakenOnce()
    {
        var database = await MigratedDatabaseAsync();
        await PostgresFixture.ExecuteAsync(database.Migrator, InsertEntry(_tenantA, seq: 1), Ct);
        await PostgresFixture.ExecuteAsync(database.Migrator, InsertEntry(_tenantB, seq: 1), Ct); // another tenant's chain

        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => PostgresFixture.ExecuteAsync(database.Migrator, InsertEntry(_tenantA, seq: 1), Ct));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        Assert.Equal("ix_entries_tenant_id_seq", duplicate.ConstraintName);
    }

    [Theory]
    [InlineData(0L, "'{}'", NoPreviousHash, "sha256('entry')", "ck_entries_seq")]
    [InlineData(1L, "'[]'", NoPreviousHash, "sha256('entry')", "ck_entries_data")]
    [InlineData(1L, "'null'", NoPreviousHash, "sha256('entry')", "ck_entries_data")]
    [InlineData(1L, "'{}'", "decode(repeat('00', 31), 'hex')", "sha256('entry')", "ck_entries_prev_hash")]
    [InlineData(1L, "'{}'", NoPreviousHash, "decode(repeat('ab', 33), 'hex')", "ck_entries_hash")]
    public async Task AMalformedEntry_IsRefused(long seq, string data, string prevHash, string hash, string constraint)
    {
        var database = await MigratedDatabaseAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => PostgresFixture.ExecuteAsync(database.Migrator, InsertEntry(_tenantA, seq, prevHash, hash, data), Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal(constraint, refused.ConstraintName);
    }

    [Fact]
    public async Task TheModel_MatchesTheMigration_AndReadsTheTenantsEntryBack()
    {
        await using (var designTime = new AuditDesignTimeDbContextFactory().CreateDbContext([]))
        {
            Assert.False(designTime.Database.HasPendingModelChanges());
        }

        var database = await MigratedDatabaseAsync();
        var id = Guid.CreateVersion7();
        var actor = UserId.New();
        const string data = """{"before": {"accentColor": "#0f766e"}, "after": {"accentColor": "#1d4ed8"}}""";
        await ExecuteAsync(
            database.App,
            _tenantA,
            $"""
            INSERT INTO audit.entries (id, tenant_id, seq, occurred_at, recorded_at, actor_user_id, actor_display, action,
                                       subject_type, subject_id, subject_display, data, ip, user_agent, correlation_id, prev_hash, hash)
            VALUES ('{id}', '{_tenantA}', 1, '2026-12-09T15:30:00Z', '2026-12-09T15:30:01.5Z', '{actor}', 'Admin Démo', 'tenancy.branding.changed',
                    'tenant', '{_tenantA}', 'Démo', '{data}', '203.0.113.7', 'Mozilla/5.0', '4bf92f3577b34da6a3ce929d0e0e4736', {NoPreviousHash}, sha256('entry 1'))
            """);
        await ExecuteAsync(database.App, _tenantB, InsertEntry(_tenantB, seq: 1));

        await using var context = Audit(database.App, _tenantA);
        var entry = await context.Entries.AsNoTracking().SingleAsync(Ct);

        Assert.Equal(AuditEntryId.From(id), entry.Id);
        Assert.Equal(_tenantA, entry.TenantId);
        Assert.Equal(1L, entry.Seq);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 15, 30, 0, TimeSpan.Zero), entry.OccurredAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 15, 30, 1, 500, TimeSpan.Zero), entry.RecordedAt);
        Assert.Equal(actor, entry.ActorUserId);
        Assert.Equal("Admin Démo", entry.ActorDisplay);
        Assert.Null(entry.OnBehalfOfUserId);
        Assert.Equal("tenancy.branding.changed", entry.Action);
        Assert.Equal(("tenant", _tenantA.ToString(), "Démo"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(data), JsonNode.Parse(entry.Data))); // jsonb keeps the values, not the keys' order
        Assert.Equal(IPAddress.Parse("203.0.113.7"), entry.Ip);
        Assert.Equal(("Mozilla/5.0", "4bf92f3577b34da6a3ce929d0e0e4736"), (entry.UserAgent, entry.CorrelationId));
        Assert.Equal(new byte[AuditEntry.HashLength], entry.PrevHash);
        Assert.Equal(SHA256.HashData("entry 1"u8), entry.Hash);
    }

    private async Task<TestDatabase> MigratedDatabaseAsync()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await MigrateAsync(database);
        return database;
    }

    // As the migration service: as sgc_migrator, the default privileges first, and the module's persistence only.
    private static async Task MigrateAsync(TestDatabase database)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", database.Migrator)])
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddLogging().AddAuditPersistence(configuration);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        await DatabaseMigration.RunAsync(provider, seedDevelopmentData: false, Ct);
    }

    // Column-level rights count too: an UPDATE granted on one column would let the Host change it.
    private static Task<List<string>> AppRolePrivilegesAsync(TestDatabase database) =>
        PostgresFixture.QueryAsync(
            database.Superuser,
            """
            SELECT privilege FROM unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN']) AS privilege
            WHERE has_table_privilege('sgc_app', 'audit.entries', privilege)
               OR (privilege IN ('SELECT', 'INSERT', 'UPDATE', 'REFERENCES') AND has_any_column_privilege('sgc_app', 'audit.entries', privilege))
            ORDER BY privilege
            """,
            reader => reader.GetString(0),
            Ct);

    // An entry with the required columns only. The values are written by the test.
    private static string InsertEntry(TenantId tenant, long seq, string prevHash = NoPreviousHash, string? hash = null, string data = "'{}'")
    {
        hash ??= $"sha256('entry {seq}')";
        return $$"""
            INSERT INTO audit.entries (id, tenant_id, seq, occurred_at, recorded_at, action, data, prev_hash, hash)
            VALUES ('{{Guid.CreateVersion7()}}', '{{tenant}}', {{seq}}, now(), now(), 'tests.entry.added', {{data}}, {{prevHash}}, {{hash}})
            """;
    }

    private static async Task ExecuteAsync(string connectionString, TenantId? tenant, string sql)
    {
        await using var connection = await OpenInTenantAsync(connectionString, tenant);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> CountAsync(string connectionString, TenantId? tenant)
    {
        await using var connection = await OpenInTenantAsync(connectionString, tenant);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM audit.entries", connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    // A connection in the tenant, as the Host's connections are (app.tenant_id), or in none.
    private static async Task<NpgsqlConnection> OpenInTenantAsync(string connectionString, TenantId? tenant)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand($"SELECT set_config('{TenantRlsMigrationExtensions.TenantSetting}', @tenant, false)", connection);
        command.Parameters.AddWithValue("tenant", tenant?.ToString() ?? "");
        await command.ExecuteNonQueryAsync(Ct);
        return connection;
    }

    private static AuditDbContext Audit(string connectionString, TenantId tenant)
    {
        var tenantContext = new TenantContext();
        tenantContext.Set(tenant);
        return new AuditDbContext(new DbContextOptionsBuilder<AuditDbContext>().UseModulePostgres(connectionString, AuditDbContext.Schema).Options, tenantContext);
    }
}
