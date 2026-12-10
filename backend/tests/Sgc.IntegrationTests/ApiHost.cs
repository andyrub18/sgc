using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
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
using Microsoft.Extensions.Options;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Modules.Identity;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authorization;
using Sgc.Modules.Tenancy;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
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

/// <summary>A signed-in user of <see cref="ApiHost"/>: SGC's claims, as sign-in adds them (D3), and Keycloak's realm roles.</summary>
/// <param name="Id">The user's id in SGC.</param>
/// <param name="Roles">The realm roles in the session's <c>roles</c> claim.</param>
internal sealed record TestUser(UserId Id, params string[] Roles)
{
    /// <summary>A user with the realm role <c>sgc-admin</c>, who holds every permission in Phase 0 (D4).</summary>
    public static TestUser Admin() => new(UserId.New(), TemporaryPermissionResolver.AdminRole);

    /// <summary>A user without SGC's role, who holds the read permissions in Phase 0 (D4).</summary>
    public static TestUser Reader() => new(UserId.New(), "default-roles-sgc-dev");
}

/// <summary>
/// A Host on Kestrel, set up like the real one (Program.cs): error handling, tenant resolution, authentication and authorization, the API conventions,
/// messaging, the Tenancy and Audit modules, and the Identity module's users and queries, connected as <c>sgc_app</c> to a database that
/// the migration service's steps prepared.
/// </summary>
/// <remarks>
/// ADR-0006 (Testing): a test authentication handler signs requests in instead of Keycloak (<see cref="TestUser"/>, sent in headers).
/// Permissions are decided by the Phase 0 resolver, and the session's user id is read through Identity's <see cref="IIdentityQueries"/>, as in the Host.
/// Sign-in itself is tested against Keycloak (<c>BffHost</c>).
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
                         .AddAuditPersistence(migratorSettings)
                         .BuildServiceProvider())
        {
            await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct);
        }

        var tenantId = TenantId.From(Assert.Single(await PostgresFixture.QueryAsync(
            database.Superuser, $"SELECT id FROM tenancy.tenants WHERE slug = '{options.TenantSlug}'", reader => reader.GetGuid(0), Ct)));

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
            .AddAuditModule(builder.Configuration);
        builder.Services
            .AddAuthentication(TestAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, configureOptions: null);

        // PHASE-1: the Access module's resolver, as in the Host.
        builder.Services.AddPermissionAuthorization<TemporaryPermissionResolver>();

        // The part of the Identity module that other modules use, and the users it reads (AddIdentityModule would add its own authentication).
        builder.Services.AddIdentityPersistence(builder.Configuration).AddScoped<IIdentityQueries, IdentityQueries>();
        if (options.RecordEvents)
        {
            builder.Services.AddMessageHandlers(typeof(ApiHost).Assembly).AddSingleton<RecordedEvents>();
        }

        options.ConfigureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.UseErrorHandling();
        app.UseTenantResolution();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapTenancyEndpoints();
        app.MapAuditEndpoints();
        await app.StartAsync(Ct);

        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single());
        return new ApiHost(app, database, tenantId, address);
    }

    /// <summary>
    /// Sends a request as the SPA does: JSON, with <c>X-CSRF: 1</c> unless <paramref name="csrf"/> is false,
    /// and signed in as <paramref name="user"/>, or anonymous. <paramref name="headers"/> adds the browser's own headers.
    /// </summary>
    public Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, TestUser? user, object? body = null, bool csrf = true, Action<HttpRequestHeaders>? headers = null)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Accept.ParseAdd("application/json");
        headers?.Invoke(request.Headers);
        if (csrf)
        {
            request.Headers.Add("X-CSRF", "1");
        }

        if (user is not null)
        {
            request.Headers.Add(TestAuthentication.UserHeader, user.Id.ToString());
            request.Headers.Add(TestAuthentication.RolesHeader, string.Join(',', user.Roles));
        }

        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json");
        }

        return _client.SendAsync(request, Ct);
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
            ])
            .Build();

    /// <summary>
    /// Signs a request in from its headers, with the claims that the session carries after a real sign-in: <c>sub</c>, SGC's <c>sgc:user_id</c>
    /// and <c>sgc:tenant_id</c> (the request's tenant, already resolved), and the realm roles as <c>roles</c>, the role claim type (D2).
    /// A request without the user header is anonymous.
    /// </summary>
    private sealed class TestAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, ITenantContext tenantContext)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Test";

        public const string UserHeader = "X-Test-User";

        public const string RolesHeader = "X-Test-Roles";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userId))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims =
            [
                new("sub", userId.ToString()),
                new(SgcClaimTypes.UserId, userId.ToString()),
                new(SgcClaimTypes.TenantId, tenantContext.TenantId.ToString()),
                .. Request.Headers[RolesHeader].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(role => new Claim("roles", role)),
            ];
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName, nameType: "name", roleType: "roles"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
    }
}
