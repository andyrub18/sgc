using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sgc.Modules.Identity;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Telemetry;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Persistence;

/// <summary>
/// What the migration service does (task H2), as <c>sgc_migrator</c> on a database the init scripts prepared:
/// each module's migrations, the application role kept off the migration history, and development data.
/// </summary>
public sealed class DatabaseMigrationTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_AppliesEachModulesMigrations_AsTheMigrator_ForTheAppRoleToUseUnderRowLevelSecurity()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var services = Services(database);

        await DatabaseMigration.RunAsync(services, seedDevelopmentData: false, Ct);

        Assert.Equal(
            [("calendar", "sgc_migrator"), ("notebook", "sgc_migrator"), (MessagingRegistration.Schema, "sgc_migrator")],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT nspname, pg_get_userbyid(nspowner) FROM pg_namespace WHERE nspname IN ('calendar', 'notebook', 'wolverine') ORDER BY nspname",
                reader => (reader.GetString(0), reader.GetString(1)),
                Ct));
        Assert.Equal(
            ["20261207000000_CreateNotes"],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT migration_id FROM notebook.__ef_migrations_history", reader => reader.GetString(0), Ct));

        // The table the migration created: the application role writes and reads it, in its own tenant only.
        var tenantA = TenantId.New();
        await AsAppRoleAsync(database, tenantA, "INSERT INTO notebook.notes (id, tenant_id, text) VALUES (@id, @tenant::uuid, 'a')", Guid.CreateVersion7());
        Assert.Equal(1L, await AsAppRoleAsync(database, tenantA, "SELECT count(*) FROM notebook.notes"));
        Assert.Equal(0L, await AsAppRoleAsync(database, TenantId.New(), "SELECT count(*) FROM notebook.notes"));
    }

    // Task C7: the run is one trace, so that its queries are recorded: Npgsql's spans without a parent aren't.
    [Fact]
    public async Task Run_IsOneSpan_WithItsQueriesInside()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is SgcTelemetry.SourceName or "Npgsql" or nameof(DatabaseMigrationTests),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource(nameof(DatabaseMigrationTests));
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var services = Services(database);
        Activity.Current = null;

        // Other tests run migrations at the same time: this test's run is the one under its own span.
        using (var test = source.StartActivity("test")!)
        {
            await DatabaseMigration.RunAsync(services, seedDevelopmentData: true, Ct);
        }

        var testSpan = Assert.Single(spans, span => span.Source.Name == nameof(DatabaseMigrationTests));
        var run = Assert.Single(spans, span => span.DisplayName == "Migrate the database" && span.ParentSpanId == testSpan.SpanId);
        Assert.Equal(SgcTelemetry.SourceName, run.Source.Name);
        var queries = spans.Where(span => span.Source.Name == "Npgsql" && span.TraceId == run.TraceId).ToList();
        Assert.True(queries.Count > 5, $"Only {queries.Count} queries of the run were recorded.");
        Assert.All(queries, query => Assert.NotEqual(default, query.ParentSpanId));
    }

    [Fact]
    public async Task Run_KeepsTheAppRoleOffEveryMigrationHistory()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var services = Services(database);

        await DatabaseMigration.RunAsync(services, seedDevelopmentData: false, Ct);

        foreach (var schema in (string[])["calendar", "notebook"])
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(
                () => PostgresFixture.ExecuteAsync(database.App, $"SELECT * FROM {schema}.__ef_migrations_history", Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    [Fact]
    public async Task Run_KeepsTheAppRoleOffEveryMigrationHistory_EvenWhenAModulesMigrationFails()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var services = Services(
            database,
            configure: (modules, configuration) => modules.AddModuleDbContext<BrokenDbContext>(configuration, BrokenDbContext.Schema));

        var failure = await Assert.ThrowsAsync<PostgresException>(() => DatabaseMigration.RunAsync(services, seedDevelopmentData: false, Ct));
        Assert.Equal(PostgresErrorCodes.DivisionByZero, failure.SqlState);

        // EF Core committed the failing module's history table before its migration, which rolled back.
        Assert.Equal(
            [0L],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT count(*) FROM broken.__ef_migrations_history", reader => reader.GetInt64(0), Ct));
        foreach (var schema in (string[])["broken", "calendar", "notebook"])
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(
                () => PostgresFixture.ExecuteAsync(database.App, $"SELECT * FROM {schema}.__ef_migrations_history", Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }

    [Fact]
    public async Task Run_AgainChangesNothing()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var services = Services(database);

        await DatabaseMigration.RunAsync(services, seedDevelopmentData: true, Ct);
        await DatabaseMigration.RunAsync(services, seedDevelopmentData: true, Ct);

        Assert.Equal(
            [1L],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT count(*) FROM notebook.__ef_migrations_history", reader => reader.GetInt64(0), Ct));
        Assert.Equal(
            [1L],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT count(*) FROM notebook.cover", reader => reader.GetInt64(0), Ct));
    }

    [Fact]
    public async Task Run_AddsDevelopmentData_OnlyWhenAsked_AfterEveryMigration()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        var seeded = new SeedLog();
        await using var services = Services(database, seeded);

        // A new database: the seeder would fail if it ran before the migration that creates its table.
        await DatabaseMigration.RunAsync(services, seedDevelopmentData: true, Ct);

        Assert.Equal([nameof(NotebookSeeder)], seeded.Runs);
        Assert.Equal(
            ["Notebook"],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT title FROM notebook.cover", reader => reader.GetString(0), Ct));

        await DatabaseMigration.RunAsync(services, seedDevelopmentData: false, Ct);

        Assert.Equal([nameof(NotebookSeeder)], seeded.Runs); // not run again
    }

    [Fact]
    public async Task Run_GivesEachSeederAScopeOfItsOwn()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        var seeded = new SeedLog();
        await using var services = Services(database, seeded, (modules, _) => modules.AddDevelopmentSeeder<CalendarSeeder>());

        await DatabaseMigration.RunAsync(services, seedDevelopmentData: true, Ct);

        // So a seeder that sets a tenant never hands it to the next one.
        Assert.Equal([nameof(NotebookSeeder), nameof(CalendarSeeder)], seeded.Runs);
        Assert.NotSame(seeded.TenantContexts[0], seeded.TenantContexts[1]);
    }

    [Fact]
    public async Task Run_ASeederWithoutATenant_CantSaveATenantOwnedRow()
    {
        // The migration service's seeders run as sgc_migrator, which bypasses row-level security: EF Core's tenant guard is what stops them (A2).
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var services = Services(database, configure: (modules, configuration) => modules
            .AddIdentityPersistence(configuration)
            .AddDevelopmentSeeder<TenantlessUserSeeder>());

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseMigration.RunAsync(services, seedDevelopmentData: true, Ct));

        Assert.Equal("No tenant is set for this scope.", failure.Message);
        Assert.Equal([0L], await PostgresFixture.QueryAsync(database.Superuser, "SELECT count(*) FROM identity.users", reader => reader.GetInt64(0), Ct));
    }

    [Fact]
    public async Task Run_FailsWithoutAConnectionString_BeforeChangingAnything()
    {
        await using var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddLogging()
            .BuildServiceProvider();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseMigration.RunAsync(services, seedDevelopmentData: false, Ct));
        Assert.Contains("'sgc'", failure.Message, StringComparison.Ordinal);
    }

    // The migration service's services, as Program.cs builds them: two modules, one development seeder, and what a test adds.
    private static ServiceProvider Services(TestDatabase database, SeedLog? seeded = null, Action<IServiceCollection, IConfiguration>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", database.Migrator)])
            .Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging()
            .AddModuleDbContext<NotebookDbContext>(configuration, NotebookDbContext.Schema)
            .AddModuleDbContext<CalendarDbContext>(configuration, CalendarDbContext.Schema)
            .AddDevelopmentSeeder<NotebookSeeder>()
            .AddSingleton(seeded ?? new SeedLog());
        configure?.Invoke(services, configuration);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static async Task<object?> AsAppRoleAsync(TestDatabase database, TenantId tenant, string sql, Guid? id = null)
    {
        await using var connection = new NpgsqlConnection(database.App);
        await connection.OpenAsync(Ct);
        await using (var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, false)", connection))
        {
            setTenant.Parameters.AddWithValue("tenant", tenant.ToString());
            await setTenant.ExecuteNonQueryAsync(Ct);
        }

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("tenant", tenant.ToString());
        command.Parameters.AddWithValue("id", id ?? Guid.Empty);
        return await command.ExecuteScalarAsync(Ct);
    }
}

/// <summary>A module whose migration creates a tenant-owned table with row-level security, and a global one for its development data.</summary>
internal sealed class NotebookDbContext(DbContextOptions<NotebookDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "notebook";
}

/// <summary>A module whose migration fails, after EF Core has created its history table.</summary>
internal sealed class BrokenDbContext(DbContextOptions<BrokenDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "broken";
}

[DbContext(typeof(BrokenDbContext))]
[Migration("20261207000000_Fails")]
internal sealed class Fails : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("SELECT 1 / 0");
}

/// <summary>A module with no migration yet: migrating it creates its schema and its history table.</summary>
internal sealed class CalendarDbContext(DbContextOptions<CalendarDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "calendar";
}

// Written by hand, as dotnet ef would write it: the contexts have no entities, so there is no model to snapshot.
[DbContext(typeof(NotebookDbContext))]
[Migration("20261207000000_CreateNotes")]
internal sealed class CreateNotes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(NotebookDbContext.Schema);
        migrationBuilder.CreateTable(
            name: "notes",
            schema: NotebookDbContext.Schema,
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                text = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_notes", note => note.id));
        migrationBuilder.EnableTenantRls(NotebookDbContext.Schema, "notes");
        migrationBuilder.CreateTable(
            name: "cover",
            schema: NotebookDbContext.Schema,
            columns: table => new { title = table.Column<string>(type: "text", nullable: false) },
            constraints: table => table.PrimaryKey("pk_cover", cover => cover.title));
    }
}

/// <summary>Records which seeders ran, and the tenant context of each one's scope.</summary>
internal sealed class SeedLog
{
    public List<string> Runs { get; } = [];

    public List<ITenantContext> TenantContexts { get; } = [];
}

/// <summary>Adds the notebook's cover once.</summary>
/// <remarks>A real seeder saves an entity through its module's context. This test module has no entities, hence the SQL.</remarks>
internal sealed class NotebookSeeder(NotebookDbContext notebook, ITenantContext tenantContext, SeedLog log) : IDevelopmentSeeder
{
    public async Task SeedAsync(CancellationToken ct)
    {
        log.Runs.Add(nameof(NotebookSeeder));
        log.TenantContexts.Add(tenantContext);
        await notebook.Database.ExecuteSqlAsync($"INSERT INTO notebook.cover (title) VALUES ('Notebook') ON CONFLICT DO NOTHING", ct);
    }
}

/// <summary>A seeder of the migration service that tries to add a tenant-owned row: the migration service gives its seeders no tenant.</summary>
internal sealed class TenantlessUserSeeder(IdentityDbContext identity) : IDevelopmentSeeder
{
    public async Task SeedAsync(CancellationToken ct)
    {
        identity.Users.Add(User.SignInFirstTime(
            "https://keycloak.test/realms/sgc", "tenantless", email: null, name: null, new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero)));
        await identity.SaveChangesAsync(ct);
    }
}

/// <summary>A second seeder, which only records its scope.</summary>
internal sealed class CalendarSeeder(ITenantContext tenantContext, SeedLog log) : IDevelopmentSeeder
{
    public Task SeedAsync(CancellationToken ct)
    {
        log.Runs.Add(nameof(CalendarSeeder));
        log.TenantContexts.Add(tenantContext);
        return Task.CompletedTask;
    }
}
