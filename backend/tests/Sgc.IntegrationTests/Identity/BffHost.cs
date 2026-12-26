using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access;
using Sgc.Modules.Audit;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Modules.Identity;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Organization;
using Sgc.Modules.Tenancy;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine.Tracking;

namespace Sgc.IntegrationTests.Identity;

/// <summary>How a test Host differs from the default one.</summary>
internal sealed record BffHostOptions
{
    /// <summary>A database that another Host already uses, so with the same Data Protection keys. By default, a new one.</summary>
    public TestDatabase? Database { get; init; }

    /// <summary>The tenant that every request resolves to (<c>Tenancy:Mode=Single</c>). The Host adds it to the database if it's missing.</summary>
    public string TenantSlug { get; init; } = BffHost.DemoTenantSlug;

    /// <summary>Another OpenID Connect authority than Keycloak.</summary>
    public string? Authority { get; init; }

    /// <summary>
    /// Whether handlers record the events that reach them (<see cref="BffHost.Events"/>), beside the audit module's handler, which always runs (F2b).
    /// </summary>
    public bool RecordEvents { get; init; }

    /// <summary>Records the Host's logs, for a test that checks what's logged. By default the Host logs nothing.</summary>
    public LogRecorder? Logs { get; init; }
}

/// <summary>
/// A Host on Kestrel, set up like the real one (Program.cs): error handling, tenant resolution, authentication and authorization,
/// the Tenancy, Identity, Organization, Access and Audit modules and messaging, connected as <c>sgc_app</c> to a database that the migration service's steps prepared.
/// Its OpenID Connect provider is the Keycloak of <see cref="KeycloakFixture"/>, with the development realm.
/// </summary>
/// <remarks>
/// It starts in Development, so the development tenant's seeders run as in the Host: Identity's adds the realm's accounts (D1), and Access's
/// gives the tenant its default roles (C3) and <c>admin@demo.test</c> Tenant Admin (C7), which the audit log records.
/// </remarks>
internal sealed class BffHost : IAsyncDisposable
{
    /// <summary>The tenant of the development environment (E1).</summary>
    public const string DemoTenantSlug = "demo";

    /// <summary>The Vite origin of the development realm's redirect URIs (task D1). <see cref="TestBrowser"/> maps it to the Host's real address.</summary>
    public static readonly Uri PublicOrigin = new("http://localhost:3000");

    /// <summary>
    /// The permission of <c>GET /api/v1/probe/managed</c>: registered with Tenant reach, so a role assignment at Tenant scope gives it,
    /// such as <c>admin@demo.test</c>'s Tenant Admin (D4, ADR-0028, C7). It's in the Host's permission catalog, as a module's would be (D5).
    /// </summary>
    public const string ProbeManagePermission = "probe.things.manage";

    private readonly WebApplication _app;

    private BffHost(WebApplication app, TestDatabase database, TenantId tenantId, Uri address, TestClock clock)
    {
        _app = app;
        Database = database;
        TenantId = tenantId;
        Address = address;
        Clock = clock;
    }

    public TestDatabase Database { get; }

    /// <summary>The id of the tenant that every request resolves to.</summary>
    public TenantId TenantId { get; }

    public Uri Address { get; }

    public TestClock Clock { get; }

    /// <summary>The events handled so far, on a Host that records them (<see cref="BffHostOptions.RecordEvents"/>).</summary>
    public RecordedEvents Events => _app.Services.GetRequiredService<RecordedEvents>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<BffHost> StartAsync(RolesDatabase roles, KeycloakFixture keycloak, BffHostOptions? options = null)
    {
        options ??= new BffHostOptions();
        var database = options.Database ?? await roles.CreateDatabaseAsync(Ct);
        var authority = options.Authority ?? keycloak.Authority;

        // The migration service's steps, as sgc_migrator: Wolverine's storage, the modules' migrations, then the tenant (the development seeder).
        // Running them again on a database that has them adds only a missing tenant.
        var migratorSettings = Settings(database.Migrator, options.TenantSlug, authority, keycloak);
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

        var tenantId = TenantId.From((await PostgresFixture.QueryAsync(
            database.Superuser, $"SELECT id FROM tenancy.tenants WHERE slug = '{options.TenantSlug}'", reader => reader.GetGuid(0), Ct)).Single());

        var clock = new TestClock();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        if (options.Logs is { } logs)
        {
            builder.Logging.AddProvider(logs);
        }

        builder.Configuration.AddConfiguration(Settings(database.App, options.TenantSlug, authority, keycloak));
        builder.Host.UseDefaultServiceProvider(serviceProvider => (serviceProvider.ValidateScopes, serviceProvider.ValidateOnBuild) = (true, true));
        builder.Services
            .AddSingleton<TimeProvider>(clock)
            .AddErrorHandling()
            .AddApi()
            .AddSharedInfrastructure()
            .AddMessaging()
            .AddTenancyModule(builder.Configuration)
            .AddIdentityModule(builder.Configuration)
            .AddOrganizationModule(builder.Configuration)
            .AddAccessModule(builder.Configuration)
            .AddAuditModule(builder.Configuration)
            .AddPermissions(PermissionReach.Tenant, ProbeManagePermission);
        if (options.RecordEvents)
        {
            builder.Services.AddMessageHandlers(typeof(BffHost).Assembly).AddSingleton<RecordedEvents>();
        }

        var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapIdentityEndpoints();
        var probe = app.MapApiGroup("probe");
        probe.MapGet("/", () => "ok").RequireAuthorization();
        probe.MapGet("/managed", () => "managed").RequirePermission(ProbeManagePermission);
        await app.StartAsync(Ct);

        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());
        return new BffHost(app, database, tenantId, address, clock);
    }

    public TestBrowser Browser() => new(PublicOrigin, Address);

    /// <summary>The ticket inside the browser's session cookie, decrypted with the Host's Data Protection keys.</summary>
    public AuthenticationTicket ReadSessionTicket(TestBrowser browser)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var options = CookieOptions();
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = browser.CookieHeader;
        var cookie = options.CookieManager.GetRequestCookie(context, BffAuthentication.CookieName);
        return options.TicketDataFormat.Unprotect(cookie) ?? throw new InvalidOperationException("The session cookie can't be read.");
    }

    /// <summary>A session cookie's value for <paramref name="ticket"/>, encrypted as the Host encrypts its own.</summary>
    public string ProtectSessionTicket(AuthenticationTicket ticket) => CookieOptions().TicketDataFormat.Protect(ticket);

    /// <summary>A scope of the Host's services in its tenant, as a request or a message of that tenant has.</summary>
    public AsyncServiceScope CreateScope()
    {
        var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(TenantId);
        return scope;
    }

    /// <summary>The users of the Host's tenant, read as a request of that tenant reads them.</summary>
    public async Task<List<User>> UsersAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(TenantId);
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Users.AsNoTracking().ToListAsync(Ct);
    }

    /// <summary>The audit entries of the Host's tenant, in chain order, read as a request of that tenant reads them.</summary>
    public async Task<List<AuditEntry>> AuditEntriesAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(TenantId);
        return await scope.ServiceProvider.GetRequiredService<AuditDbContext>().Entries.AsNoTracking().OrderBy(entry => entry.Seq).ToListAsync(Ct);
    }

    /// <summary>
    /// Changes the branding of the Host's tenant straight in the database, outside this Host: no domain rules and no event.
    /// The values go into the SQL as they are, so pass constants without quotes.
    /// </summary>
    public Task SetBrandingAsync(string displayName, string accentColor) =>
        PostgresFixture.ExecuteAsync(
            Database.Superuser,
            $"UPDATE tenancy.tenants SET display_name = '{displayName}', accent_color = '{accentColor}' WHERE id = '{TenantId}'",
            Ct);

    /// <summary>Runs <paramref name="action"/>, then waits until every message it led to has been handled.</summary>
    public Task<ITrackedSession> TrackAsync(Func<Task> action) =>
        _app.TrackActivity(TimeSpan.FromSeconds(30)).ExecuteAndWaitAsync(_ => action());

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }

    private static IConfiguration Settings(string connectionString, string tenantSlug, string authority, KeycloakFixture keycloak) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString),
                new("Tenancy:DefaultTenantSlug", tenantSlug),
                new("IdentityProvider:Authority", authority),
                new("IdentityProvider:ClientId", "sgc-web"),
                new("IdentityProvider:ClientSecret", keycloak.ClientSecret),
                new("IdentityProvider:Admin:ClientSecret", keycloak.AdminApiClientSecret),
                new("Bff:PublicOrigin", PublicOrigin.GetLeftPart(UriPartial.Authority)),
            ])
            .Build();

    /// <summary>The Host's permission catalog (D5): every module's permissions, and the probe's.</summary>
    public PermissionCatalog Catalog() => _app.Services.GetRequiredService<PermissionCatalog>();

    /// <summary>The OpenID Connect handler's options, as the Identity module configured them.</summary>
    public OpenIdConnectOptions OpenIdConnectOptions() =>
        _app.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(BffAuthentication.OpenIdConnectScheme);

    private CookieAuthenticationOptions CookieOptions() =>
        _app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(BffAuthentication.CookieScheme);
}

/// <summary>A clock that starts now, for Keycloak's tokens, and moves forward when a test says so.</summary>
internal sealed class TestClock : TimeProvider
{
    private TimeSpan _offset;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

    // Elapsed times are measured with this one.
    public override long GetTimestamp() => base.GetTimestamp() + (long)(_offset.TotalSeconds * TimestampFrequency);

    public void Advance(TimeSpan by) => _offset += by;
}
