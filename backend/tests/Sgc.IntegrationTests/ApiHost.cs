using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.IntegrationTests.Identity;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access;
using Sgc.Modules.Audit;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Modules.Identity;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Modules.Organization;
using Sgc.Modules.Tenancy;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine.Tracking;

namespace Sgc.IntegrationTests;

/// <summary>How a test Host differs from the default one.</summary>
internal sealed record ApiHostOptions
{
    /// <summary>A database that another Host already uses. By default, a new one.</summary>
    public TestDatabase? Database { get; init; }

    /// <summary>The tenant that every request resolves to (<c>Tenancy:Mode=Single</c>). The Host adds it to the database if it's missing.</summary>
    public string TenantSlug { get; init; } = "demo";

    /// <summary>Services to add or replace, after the Host's own.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; init; }

    /// <summary>
    /// Whether handlers record the events that reach them (<see cref="ApiHost.Events"/>), beside the audit module's handler, which always runs (F2b).
    /// </summary>
    public bool RecordEvents { get; init; }
}

/// <summary>
/// A Host on Kestrel, set up like the real one (Program.cs): error handling, tenant resolution, authentication and authorization, the API conventions,
/// messaging, the Tenancy, Organization, Access and Audit modules, and the Identity module's users (their invitations and
/// <see cref="IIdentityQueries"/>), connected as <c>sgc_app</c> to a database that the migration service's steps prepared.
/// </summary>
/// <remarks>
/// ADR-0006 (Testing): a test authentication handler signs requests in instead of Keycloak (<see cref="TestUser"/>, sent in headers).
/// Permissions are decided by the Access module's resolver, from role assignments (C7), and the session's user id is read through Identity's
/// <see cref="IIdentityQueries"/>, as in the Host. Each tenant it serves has its administrator, with Tenant Admin, and its reader, with no role
/// (<see cref="TestUser.AddToTenantAsync"/>). Sign-in itself is tested against Keycloak (<c>BffHost</c>), and so is the identity provider's admin port,
/// which <see cref="IdentityProvider"/> stands in for here.
/// </remarks>
internal sealed class ApiHost : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _client;

    private ApiHost(WebApplication app, TestDatabase database, TenantId tenantId, Uri address)
    {
        _app = app;
        Database = database;
        TenantId = tenantId;
        _client = new HttpClient { BaseAddress = address };
    }

    public TestDatabase Database { get; }

    /// <summary>The id of the tenant that every request resolves to.</summary>
    public TenantId TenantId { get; }

    /// <summary>The id of the tenant's administrator, whom <see cref="TestUser.Admin"/> signs in as, such as an audit entry's actor.</summary>
    public UserId AdminId => TestUser.AdminIn(TenantId);

    /// <summary>The id of the tenant's reader, a user with no role, whom <see cref="TestUser.Reader"/> signs in as.</summary>
    public UserId ReaderId => TestUser.ReaderIn(TenantId);

    /// <summary>The identity provider's admin port, in memory: the accounts it has, the calls it got, and the calls it fails.</summary>
    public FakeIdentityProvider IdentityProvider => _app.Services.GetRequiredService<FakeIdentityProvider>();

    /// <summary>The issuer of the users the Host invites, the identity provider's <c>IdentityProvider:Authority</c> without a final slash.</summary>
    public const string Issuer = "https://id.sgc.test/realms/sgc";

    /// <summary>The events handled so far, on a Host that records them (<see cref="ApiHostOptions.RecordEvents"/>).</summary>
    public RecordedEvents Events => _app.Services.GetRequiredService<RecordedEvents>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<ApiHost> StartAsync(RolesDatabase roles, ApiHostOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        options ??= new ApiHostOptions();
        var database = options.Database ?? await roles.CreateDatabaseAsync(Ct);

        // The migration service's steps, as sgc_migrator: Wolverine's storage, the modules' migrations, then the tenant (the development seeder).
        // Running them again on a database that has them adds only a missing tenant.
        var migratorSettings = Settings(database.Migrator, options.TenantSlug);
        await using (var migrationService = new ServiceCollection()
                         .AddSingleton(migratorSettings)
                         .AddLogging()
                         .AddTenancyPersistence(migratorSettings)
                         .AddIdentityPersistence(migratorSettings)
                         .AddOrganizationPersistence(migratorSettings)
                         .AddAccessPersistence(migratorSettings)
                         .AddAuditPersistence(migratorSettings)
                         .BuildServiceProvider())
        {
            await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct);
        }

        var tenantId = TenantId.From(Assert.Single(await PostgresFixture.QueryAsync(
            database.Superuser, $"SELECT id FROM tenancy.tenants WHERE slug = '{options.TenantSlug}'", reader => reader.GetGuid(0), Ct)));
        await TestUser.AddToTenantAsync(database.Superuser, tenantId, Ct);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddConfiguration(Settings(database.App, options.TenantSlug));
        builder.Host.UseDefaultServiceProvider(serviceProvider => (serviceProvider.ValidateScopes, serviceProvider.ValidateOnBuild) = (true, true));
        builder.Services
            .AddErrorHandling()
            .AddApi()
            .AddSharedInfrastructure()
            .AddMessaging()
            .AddTenancyModule(builder.Configuration)
            .AddOrganizationModule(builder.Configuration)
            .AddAccessModule(builder.Configuration)
            .AddAuditModule(builder.Configuration);
        builder.Services
            .AddAuthentication(TestAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, configureOptions: null);

        // The Identity module's users, which other modules read, without its authentication: AddIdentityModule would add its own.
        // The identity provider's admin port is in memory.
        builder.Services
            .AddIdentityPersistence(builder.Configuration)
            .AddIdentityUsers(builder.Configuration)
            .AddSingleton<FakeIdentityProvider>()
            .AddSingleton<IIdentityProviderAdmin>(services => services.GetRequiredService<FakeIdentityProvider>())
            .AddOptions<IdentityProviderOptions>().Bind(builder.Configuration.GetSection(IdentityProviderOptions.SectionName));
        if (options.RecordEvents)
        {
            builder.Services.AddMessageHandlers(typeof(ApiHost).Assembly).AddSingleton<RecordedEvents>();
        }

        // Unlike the real Host in Development, it runs no seeder of the development tenant, such as Access's default roles (C3):
        // an endpoint's tests start from a tenant with its administrator and reader only. DefaultRolesTests runs that step itself.
        builder.Services.Remove(builder.Services.Single(descriptor => descriptor.ImplementationType == typeof(DevelopmentTenantSeeding)));

        options.ConfigureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapTenancyEndpoints();
        app.MapOrganizationEndpoints();
        app.MapAccessEndpoints();
        app.MapAuditEndpoints();
        app.MapIdentityUserEndpoints();
        await app.StartAsync(Ct);

        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());
        return new ApiHost(app, database, tenantId, address);
    }

    /// <summary>
    /// Sends a request as the SPA does: JSON, with <c>X-CSRF: 1</c> unless <paramref name="csrf"/> is false,
    /// and signed in as <paramref name="user"/>, or anonymous. <paramref name="headers"/> adds the browser's own headers.
    /// </summary>
    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, TestUser? user, object? body = null, bool csrf = true, Action<HttpRequestHeaders>? headers = null)
    {
        using var request = SpaRequest.Create(method, path, user, body, csrf, headers);
        return await _client.SendAsync(request, Ct);
    }

    /// <summary>A scope of the Host's services in <paramref name="tenantId"/>, as a request or a message of that tenant has, or without a tenant.</summary>
    public AsyncServiceScope CreateScope(TenantId? tenantId)
    {
        var scope = _app.Services.CreateAsyncScope();
        if (tenantId is { } tenant)
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant);
        }

        return scope;
    }

    /// <summary>
    /// Runs <paramref name="action"/>, then waits until every message it led to has been handled. A handler's exception fails the test,
    /// unless <paramref name="expectFailures"/>.
    /// </summary>
    public Task<ITrackedSession> TrackAsync(Func<Task> action, bool expectFailures = false)
    {
        var tracking = _app.TrackActivity(TimeSpan.FromSeconds(30));
        return (expectFailures ? tracking.DoNotAssertOnExceptionsDetected() : tracking).ExecuteAndWaitAsync(_ => action());
    }

    /// <summary>The audit entries of <paramref name="tenantId"/>, by default the Host's tenant, in chain order, read as a request of that tenant reads them.</summary>
    public async Task<List<AuditEntry>> AuditEntriesAsync(TenantId? tenantId = null)
    {
        await using var scope = CreateScope(tenantId ?? TenantId);
        return await scope.ServiceProvider.GetRequiredService<AuditDbContext>().Entries.AsNoTracking().OrderBy(entry => entry.Seq).ToListAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }

    private static IConfiguration Settings(string connectionString, string tenantSlug) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString),
                new("Tenancy:Mode", "Single"),
                new("Tenancy:DefaultTenantSlug", tenantSlug),
                new($"{IdentityProviderOptions.SectionName}:Authority", $"{Issuer}/"),
            ])
            .Build();
}
