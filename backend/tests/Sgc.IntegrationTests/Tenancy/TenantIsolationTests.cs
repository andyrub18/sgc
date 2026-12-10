using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Tenancy;

/// <summary>
/// ADR-0005's two layers against a real Postgres: the EF Core query filter and interceptors, and row-level security.
/// Each layer is also checked alone: the superuser bypasses row-level security, and raw SQL bypasses the query filter.
/// </summary>
public sealed class TenantIsolationTests(PostgresFixture postgres)
{
    private static readonly TenantId _tenantA = TenantId.New();
    private static readonly TenantId _tenantB = TenantId.New();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachTenant_SeesOnlyItsOwnRows()
    {
        var database = await CreateSeededDatabaseAsync();

        Assert.Equal(["note of A"], await TextsAsync(database.App, _tenantA));
        Assert.Equal(["note of B"], await TextsAsync(database.App, _tenantB));
    }

    [Fact]
    public async Task QueryFilter_AloneKeepsTenantsApart()
    {
        var database = await CreateSeededDatabaseAsync();

        // The superuser bypasses row-level security, so only the query filter is at work here.
        await using var context = Notes(database.Admin, _tenantA);
        Assert.Equal(["note of A"], await context.Notes.Select(note => note.Text).ToListAsync(Ct));
        Assert.Equal(2, await context.Notes.IgnoreQueryFilters().CountAsync(Ct));
    }

    [Fact]
    public async Task RowLevelSecurity_AloneKeepsTenantsApart()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, _tenantB);

        Assert.Equal(["note of B"], await context.Notes.IgnoreQueryFilters().Select(note => note.Text).ToListAsync(Ct));
        Assert.Equal(["note of B"], await context.Database.SqlQuery<string>($"SELECT text AS \"Value\" FROM notes.notes").ToListAsync(Ct));
    }

    [Fact]
    public async Task APooledConnection_GetsTheTenantOfEachContextThatOpensIt()
    {
        // The Host pools its connections, so one connection serves contexts of every tenant in turn. Each open sets app.tenant_id again:
        // the connection that served tenant A shows tenant B only B's rows, and a context without a tenant none. The test databases don't pool,
        // so this one test does, with a pool of one connection.
        var database = await CreateSeededDatabaseAsync();
        var pooled = new NpgsqlConnectionStringBuilder(database.App) { Pooling = true, MaxPoolSize = 1 }.ConnectionString;
        List<(string Rows, int Backend)> seen = [];

        foreach (var tenant in (TenantId?[])[_tenantA, _tenantB, null, _tenantA])
        {
            await using var context = Notes(pooled, tenant);
            await context.Database.OpenConnectionAsync(Ct);
            var rows = await context.Database.SqlQuery<string>($"SELECT text AS \"Value\" FROM notes.notes").ToListAsync(Ct);
            var backend = await context.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync(Ct);
            seen.Add((string.Join(',', rows), backend));
        }

        await using (var connection = new NpgsqlConnection(pooled))
        {
            NpgsqlConnection.ClearPool(connection);
        }

        Assert.Equal(["note of A", "note of B", "", "note of A"], seen.Select(row => row.Rows));
        Assert.Single(seen.Select(row => row.Backend).Distinct()); // one connection all along
    }

    [Fact]
    public async Task SaveChanges_StampsTheCurrentTenantOnNewRows()
    {
        var database = await CreateSeededDatabaseAsync();

        var tenants = await PostgresFixture.QueryAsync(
            database.Admin, "SELECT text, tenant_id FROM notes.notes ORDER BY text", reader => (reader.GetString(0), reader.GetGuid(1)), Ct);

        Assert.Equal([("note of A", _tenantA.Value), ("note of B", _tenantB.Value)], tenants);
    }

    [Fact]
    public async Task SaveChanges_RefusesARowOfAnotherTenant()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, _tenantB);

        context.Notes.Add(new Note { TenantId = _tenantA, Text = "forged" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(Ct));
        Assert.Equal(2, await CountAllAsync(database.Admin));
    }

    [Fact]
    public async Task SaveChanges_RefusesToMoveARowToAnotherTenant()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, _tenantB);
        var note = await context.Notes.SingleAsync(Ct);

        context.Entry(note).Property(nameof(Note.TenantId)).CurrentValue = _tenantA;

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task RowLevelSecurity_RejectsAnInsertForAnotherTenant()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, _tenantB);

        // Raw SQL skips the interceptor; the policy's WITH CHECK still refuses the row.
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO notes.notes (id, tenant_id, text) VALUES ({Guid.CreateVersion7()}, {_tenantA.Value}, 'forged')", Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Equal(2, await CountAllAsync(database.Admin));
    }

    [Fact]
    public async Task WithoutATenant_QueriesAndWritesFail_AndRawSqlSeesNoRows()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, tenant: null);

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => context.Notes.ToListAsync(Ct));
        Assert.Empty(await context.Database.SqlQuery<string>($"SELECT text AS \"Value\" FROM notes.notes").ToListAsync(Ct));

        context.Notes.Add(new Note { Text = "unscoped" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task SaveChanges_CannotOverwriteAnotherTenantsRow_EvenWithoutRowLevelSecurity()
    {
        var database = await CreateSeededDatabaseAsync();
        var idOfA = await IdOfAsync(database.Admin, "note of A");

        // The superuser bypasses row-level security; tenant_id as a concurrency token still limits the UPDATE to tenant B's rows.
        await using var context = Notes(database.Admin, _tenantB);
        context.Notes.Update(new Note { Id = idOfA, TenantId = _tenantB, Text = "overwritten by B" });

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync(Ct));
        Assert.Equal(
            ["note of A"],
            await PostgresFixture.QueryAsync(database.Admin, $"SELECT text FROM notes.notes WHERE id = '{idOfA}'", reader => reader.GetString(0), Ct));
    }

    [Fact]
    public async Task ExecuteUpdate_CannotMoveRowsToAnotherTenant()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, _tenantB);

        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            context.Notes.ExecuteUpdateAsync(setters => setters.SetProperty(note => note.TenantId, _tenantA), Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task ExecuteDelete_ReachesOnlyTheCurrentTenantsRows()
    {
        var database = await CreateSeededDatabaseAsync();
        await using var context = Notes(database.App, _tenantB);

        Assert.Equal(1, await context.Notes.ExecuteDeleteAsync(Ct));
        Assert.Equal(["note of A"], await TextsAsync(database.App, _tenantA));
    }

    [Fact]
    public async Task EnableTenantRls_CreatesAnEnabledAndForcedPolicy()
    {
        var database = await CreateSeededDatabaseAsync();

        var table = await PostgresFixture.QueryAsync(
            database.Admin,
            "SELECT c.relrowsecurity, c.relforcerowsecurity FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace"
            + " WHERE n.nspname = 'notes' AND c.relname = 'notes'",
            reader => (Enabled: reader.GetBoolean(0), Forced: reader.GetBoolean(1)),
            Ct);
        var policies = await PostgresFixture.QueryAsync(
            database.Admin, "SELECT policyname FROM pg_policies WHERE schemaname = 'notes' AND tablename = 'notes'", reader => reader.GetString(0), Ct);

        Assert.Equal([(true, true)], table);
        Assert.Equal([TenantRlsMigrationExtensions.PolicyName], policies);
    }

    // A database with notes.notes under row-level security, readable and writable by the app role,
    // and one note per tenant written through EF Core as that role.
    private async Task<(string Admin, string App)> CreateSeededDatabaseAsync()
    {
        var admin = await postgres.CreateDatabaseAsync(Ct);
        await using (var context = Notes(admin, tenant: null))
        {
            await context.Database.EnsureCreatedAsync(Ct);
        }

        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        migration.EnableTenantRls(NotesDbContext.Schema, "notes");
        var enableRls = string.Join(Environment.NewLine, migration.Operations.Cast<SqlOperation>().Select(operation => operation.Sql));
        await PostgresFixture.ExecuteAsync(
            admin,
            $"""
            {enableRls}
            GRANT USAGE ON SCHEMA notes TO {PostgresFixture.AppRole};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA notes TO {PostgresFixture.AppRole};
            """,
            Ct);

        var app = postgres.AsAppRole(admin);
        foreach (var (tenant, text) in new[] { (_tenantA, "note of A"), (_tenantB, "note of B") })
        {
            await using var context = Notes(app, tenant);
            context.Notes.Add(new Note { Text = text }); // TenantId left empty: the interceptor stamps it
            await context.SaveChangesAsync(Ct);
        }

        return (admin, app);
    }

    private static async Task<List<string>> TextsAsync(string connectionString, TenantId tenant)
    {
        await using var context = Notes(connectionString, tenant);
        return await context.Notes.Select(note => note.Text).ToListAsync(Ct);
    }

    private static async Task<Guid> IdOfAsync(string adminConnectionString, string text) =>
        (await PostgresFixture.QueryAsync(adminConnectionString, $"SELECT id FROM notes.notes WHERE text = '{text}'", reader => reader.GetGuid(0), Ct)).Single();

    private static async Task<int> CountAllAsync(string adminConnectionString) =>
        (await PostgresFixture.QueryAsync(adminConnectionString, "SELECT count(*) FROM notes.notes", reader => reader.GetInt64(0), Ct)) is [var count]
            ? (int)count
            : throw new InvalidOperationException("count(*) returned no row.");

    private static NotesDbContext Notes(string connectionString, TenantId? tenant)
    {
        var tenantContext = new TenantContext();
        if (tenant is { } tenantId)
        {
            tenantContext.Set(tenantId);
        }

        return new NotesDbContext(
            new DbContextOptionsBuilder<NotesDbContext>().UseModulePostgres(connectionString, NotesDbContext.Schema).Options,
            tenantContext);
    }

    internal sealed class Note : ITenantOwned
    {
        public Guid Id { get; init; } = Guid.CreateVersion7();

        public TenantId TenantId { get; init; }

        public string Text { get; set; } = "";
    }

    internal sealed class NotesDbContext(DbContextOptions<NotesDbContext> options, ITenantContext tenantContext)
        : ModuleDbContext(options, Schema, tenantContext)
    {
        internal const string Schema = "notes";

        public DbSet<Note> Notes => Set<Note>();
    }
}
