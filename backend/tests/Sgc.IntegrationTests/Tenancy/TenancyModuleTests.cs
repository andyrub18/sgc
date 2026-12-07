using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Tenancy;
using Sgc.Modules.Tenancy.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Tenancy;

/// <summary>
/// The Tenancy module (task E1) with the real roles: the migration service creates <c>tenancy.tenants</c> and seeds the default tenant
/// as <c>sgc_migrator</c>, and the Host finds each request's tenant in it as <c>sgc_app</c>, before the request has a tenant.
/// </summary>
public sealed class TenancyModuleTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Slug = "demo";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migration_CreatesTheTenantsTable_AsAGlobalTableTheAppRoleReads()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var migrationService = MigrationServices(database);

        await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: false, Ct);

        Assert.Equal(
            [
                ("id", "uuid"), ("slug", "character varying"), ("display_name", "character varying"), ("accent_color", "character varying"),
                ("default_locale", "text"), ("enabled_locales", "ARRAY"), ("status", "text"),
            ],
            await PostgresFixture.QueryAsync(
                database.Superuser,
                "SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = 'tenancy' AND table_name = 'tenants' ORDER BY ordinal_position",
                reader => (reader.GetString(0), reader.GetString(1)),
                Ct));

        // Global (ADR-0005): no tenant_id and no row-level security, so that the directory reads it without a tenant.
        Assert.Equal(
            [false],
            await PostgresFixture.QueryAsync(
                database.Superuser, "SELECT relrowsecurity FROM pg_class WHERE oid = 'tenancy.tenants'::regclass", reader => reader.GetBoolean(0), Ct));
        Assert.Equal(
            [0L],
            await PostgresFixture.QueryAsync(database.App, "SELECT count(*) FROM tenancy.tenants", reader => reader.GetInt64(0), Ct));
    }

    [Fact]
    public async Task Seeding_AddsTheDefaultTenant_Once_AndKeepsWhatChangedSince()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var migrationService = MigrationServices(database);

        // As the migration service runs it, without messaging: the new tenant raises no integration event.
        await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct);

        var (slug, displayName, accentColor, defaultLocale, enabledLocales, status) = Assert.Single(await PostgresFixture.QueryAsync(
            database.Superuser,
            "SELECT slug, display_name, accent_color, default_locale, enabled_locales, status FROM tenancy.tenants",
            reader => (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetFieldValue<string[]>(4), reader.GetString(5)),
            Ct));
        Assert.Equal(Slug, slug);
        Assert.Equal("Organisation démo", displayName);
        Assert.Equal("#1d4ed8", accentColor);
        Assert.Equal("fr", defaultLocale);
        Assert.Equal(["fr", "ht", "en"], enabledLocales);
        Assert.Equal("Active", status);

        // A later start finds the tenant and leaves it alone, even after an administrator renamed it.
        await PostgresFixture.ExecuteAsync(database.Superuser, "UPDATE tenancy.tenants SET display_name = 'Acme'", Ct);
        await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct);

        Assert.Equal(
            ["Acme"],
            await PostgresFixture.QueryAsync(database.Superuser, "SELECT display_name FROM tenancy.tenants", reader => reader.GetString(0), Ct));
    }

    [Fact]
    public async Task Seeding_Fails_WithoutTheDefaultTenantSlug()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var migrationService = MigrationServices(database, slug: null);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct));

        Assert.StartsWith("Tenancy:DefaultTenantSlug is not configured", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Directory_FindsAnActiveTenantBySlug_AsTheAppRole()
    {
        var database = await SeededDatabaseAsync();
        await using var host = HostServices(database);
        await using var scope = host.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<ITenantDirectory>();

        Assert.Equal(await TenantIdAsync(database), await directory.FindBySlugAsync(Slug, Ct));
        Assert.Null(await directory.FindBySlugAsync("acme", Ct));
        Assert.Null(await directory.FindBySlugAsync("DEMO", Ct));
    }

    [Fact]
    public async Task Directory_IgnoresASuspendedTenant()
    {
        var database = await SeededDatabaseAsync();
        await PostgresFixture.ExecuteAsync(database.Superuser, "UPDATE tenancy.tenants SET status = 'Suspended'", Ct);
        await using var host = HostServices(database);
        await using var scope = host.CreateAsyncScope();

        Assert.Null(await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().FindBySlugAsync(Slug, Ct));
    }

    [Fact]
    public async Task TenantResolution_GivesEveryRequestTheDefaultTenant_WhileItIsActive()
    {
        var database = await SeededDatabaseAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(HostSettings(database));
        builder.Host.UseDefaultServiceProvider(options => (options.ValidateScopes, options.ValidateOnBuild) = (true, true));
        builder.Services.AddErrorHandling().AddTenancyModule(builder.Configuration);

        // The Host's pipeline, with an endpoint that shows the request's tenant.
        await using var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.MapGet("/tenant", (ITenantContext tenant) => tenant.TenantId.ToString());
        await app.StartAsync(Ct);
        using var client = new HttpClient
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single()),
        };

        Assert.Equal((await TenantIdAsync(database)).ToString(), await client.GetStringAsync(new Uri("/tenant", UriKind.Relative), Ct));

        await PostgresFixture.ExecuteAsync(database.Superuser, "UPDATE tenancy.tenants SET status = 'Suspended'", Ct);
        using var response = await client.GetAsync(new Uri("/tenant", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("tenancy.tenant.not_found", problem.RootElement.GetProperty("code").GetString());

        await app.StopAsync(Ct);
    }

    private async Task<TestDatabase> SeededDatabaseAsync()
    {
        var database = await roles.CreateDatabaseAsync(Ct);
        await using var migrationService = MigrationServices(database);
        await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct);
        return database;
    }

    private static async Task<TenantId> TenantIdAsync(TestDatabase database) =>
        TenantId.From(Assert.Single(await PostgresFixture.QueryAsync(
            database.Superuser, "SELECT id FROM tenancy.tenants WHERE slug = 'demo'", reader => reader.GetGuid(0), Ct)));

    // The migration service's view of the module (Program.cs): its persistence only, as sgc_migrator.
    private static ServiceProvider MigrationServices(TestDatabase database, string? slug = Slug)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", database.Migrator),
                new(DemoTenantSeeder.SlugSetting, slug),
            ])
            .Build();

        return new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging()
            .AddTenancyPersistence(configuration)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    // The Host's view of the module: all of it, as sgc_app.
    private static ServiceProvider HostServices(TestDatabase database)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(HostSettings(database)).Build();

        return new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging()
            .AddTenancyModule(configuration)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static Dictionary<string, string?> HostSettings(TestDatabase database) => new()
    {
        [$"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}"] = database.App,
        ["Tenancy:Mode"] = "Single",
        [DemoTenantSeeder.SlugSetting] = Slug,
    };
}
