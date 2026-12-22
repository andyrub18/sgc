using System.Net.Http.Headers;
using System.Reflection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.SignIn;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine.Tracking;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>How a test of the real Host differs from the default one.</summary>
internal sealed record HostFactoryOptions
{
    /// <summary>The Host's environment. <c>WebApplicationFactory</c> would use Development.</summary>
    public string Environment { get; init; } = Environments.Development;

    /// <summary>The tenant that every request resolves to (<c>Tenancy:Mode=Single</c>). The database has only <see cref="HostFactory.DemoTenantSlug"/>.</summary>
    public string TenantSlug { get; init; } = HostFactory.DemoTenantSlug;

    /// <summary>Services to add or replace, after the Host's own and the test authentication.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; init; }

    /// <summary>
    /// The folder the Host serves the SPA from (<see cref="TestWebRoot"/>). By default none, as in development, whatever the Host's own <c>wwwroot</c> holds.
    /// </summary>
    public string? WebRoot { get; init; }
}

/// <summary>
/// The real Host, <c>Program.cs</c> as it ships, through <c>WebApplicationFactory</c> (task I2). It connects as <c>sgc_app</c>, which owns nothing (H3),
/// to a database that the migration service's steps prepared as <c>sgc_migrator</c>: Wolverine's storage (C5), every module's migrations,
/// and the development tenant (E1).
/// </summary>
/// <remarks>
/// The session cookie and OpenID Connect stay as the Identity module configures them. <see cref="TestAuthentication"/> signs in a request
/// that carries its header (ADR-0006, Testing), as the demo tenant's own administrator or reader, whom the factory adds once the Host has started
/// (<see cref="TestUser.AddToTenantAsync"/>), or a user a test added; any other request is read by the cookie scheme, so the challenge without a session is the real one.
/// The OpenID Connect authority is never contacted: the handler reads its metadata only to sign in.
/// </remarks>
internal sealed class HostFactory : WebApplicationFactory<Program>
{
    /// <summary>The tenant that the development seeder adds (E1).</summary>
    public const string DemoTenantSlug = "demo";

    // Read by the cookie scheme or the test scheme, whichever the request is for.
    private const string SessionOrTestScheme = "SessionOrTest";

    private readonly HostFactoryOptions _options;

    private HostFactory(TestDatabase database, TenantId demoTenantId, HostFactoryOptions options)
    {
        Database = database;
        DemoTenantId = demoTenantId;
        _options = options;
    }

    public TestDatabase Database { get; }

    /// <summary>The id of the <see cref="DemoTenantSlug"/> tenant.</summary>
    public TenantId DemoTenantId { get; }

    /// <summary>The id of the demo tenant's administrator, whom <see cref="TestUser.Admin"/> signs in as there (<see cref="TestUser.AddToTenantAsync"/>).</summary>
    public UserId AdminId => TestUser.AdminIn(DemoTenantId);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Prepares a new database of <paramref name="roles"/>' container (<see cref="PrepareDatabaseAsync"/>), then starts the Host on it.</summary>
    public static async Task<HostFactory> StartAsync(RolesDatabase roles, HostFactoryOptions? options = null)
    {
        var database = await PrepareDatabaseAsync(roles);
        var demoTenantId = TenantId.From(Assert.Single(await PostgresFixture.QueryAsync(
            database.Superuser, $"SELECT id FROM tenancy.tenants WHERE slug = '{DemoTenantSlug}'", reader => reader.GetGuid(0), Ct)));

        var factory = new HostFactory(database, demoTenantId, options ?? new HostFactoryOptions());
        try
        {
            factory.StartServer();

            // Once the Host has started, so in Development after the seeders, which give the tenant its Tenant Admin role (C3).
            await TestUser.AddToTenantAsync(database.Superuser, demoTenantId, Ct);
            return factory;
        }
        catch
        {
            await factory.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// A new database of <paramref name="roles"/>' container, prepared as the migration service prepares one (H2), as <c>sgc_migrator</c>:
    /// Wolverine's storage, the migrations of every module that the Host uses, then the development seeders, which add the <see cref="DemoTenantSlug"/> tenant.
    /// </summary>
    public static async Task<TestDatabase> PrepareDatabaseAsync(RolesDatabase roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var database = await roles.CreateDatabaseAsync(Ct);

        var migratorSettings = new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", database.Migrator),
                new("Tenancy:DefaultTenantSlug", DemoTenantSlug),
            ])
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(migratorSettings).AddLogging();
        foreach (var addPersistence in ModulePersistence())
        {
            addPersistence.Invoke(null, [services, migratorSettings]);
        }

        await using (var migrationService = services.BuildServiceProvider())
        {
            await DatabaseMigration.RunAsync(migrationService, seedDevelopmentData: true, Ct);
        }

        return database;
    }

    // Each module's Add<Name>Persistence, which the migration service calls (H2), for every module the Host uses: a module added to the Host
    // is migrated here too, so the schema checks see its tables (SchemaSecurityTests).
    internal static List<MethodInfo> ModulePersistence()
    {
        const string prefix = "Sgc.Modules.";
        var modules = typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && !name.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Superset(new HashSet<string>(["Sgc.Modules.Tenancy", "Sgc.Modules.Identity", "Sgc.Modules.Audit"], StringComparer.Ordinal), modules);

        return modules.Order(StringComparer.Ordinal).Select(assembly =>
        {
            var module = assembly[prefix.Length..];
            var type = Assembly.Load(assembly).GetType($"{assembly}.{module}Module", throwOnError: true)!;
            return type.GetMethod($"Add{module}Persistence", [typeof(IServiceCollection), typeof(IConfiguration)])
                ?? throw new InvalidOperationException($"{type} has no Add{module}Persistence(IServiceCollection, IConfiguration).");
        }).ToList();
    }

    /// <summary>A client that keeps no cookies and follows no redirect, so that a test sees each response as the server sent it.</summary>
    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

    /// <summary>Sends a request as the SPA does (<see cref="SpaRequest.Create"/>).</summary>
    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, TestUser? user, object? body = null, bool csrf = true, Action<HttpRequestHeaders>? headers = null)
    {
        using var client = Client();
        using var request = SpaRequest.Create(method, path, user, body, csrf, headers);
        return await client.SendAsync(request, Ct);
    }

    /// <summary>A scope of the Host's services in <paramref name="tenantId"/>, as a request or a message of that tenant has.</summary>
    public AsyncServiceScope CreateScope(TenantId tenantId)
    {
        var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return scope;
    }

    /// <summary>Runs <paramref name="action"/>, then waits until every message it led to has been handled.</summary>
    public Task<ITrackedSession> TrackAsync(Func<Task> action) =>
        Services.GetRequiredService<IHost>().TrackActivity(TimeSpan.FromSeconds(30)).ExecuteAndWaitAsync(_ => action());

    /// <summary>
    /// A user of the demo tenant, active as a development account is (D1), and their first sign-in through the Identity module's sign-in,
    /// as the OpenID Connect callback runs it once the identity provider has vouched for the user: a sign-in never creates a user (Phase 1 task D4).
    /// The audit log records the sign-in.
    /// </summary>
    public async Task<UserId> SignInFirstTimeAsync(string name)
    {
        const string issuer = "https://keycloak.test/realms/sgc"; // IdentityProvider:Authority's, below
        var subject = Guid.NewGuid().ToString();
        await using (var scope = CreateScope(DemoTenantId))
        {
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.Add(User.CreateActive(issuer, subject, email: null, name: null));
            await identity.SaveChangesAsync(Ct);
        }

        UserId? userId = null;
        await TrackAsync(async () =>
        {
            await using var scope = CreateScope(DemoTenantId);
            var signedIn = await scope.ServiceProvider.GetRequiredService<SignInUser>().HandleAsync(issuer, subject, email: null, name, Ct);
            userId = signedIn.Value.UserId;
        });
        return userId!.Value;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(_options.Environment);

        // A web root that doesn't exist holds no index.html, so the Host serves no SPA (UseWebApp).
        builder.UseWebRoot(_options.WebRoot ?? Path.Combine(AppContext.BaseDirectory, "no-web-root"));

        // Read when the Host starts (options validated on start, the connection string when a DbContext is created), so they win over appsettings.json.
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
        [
            new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", Database.App),
            new("Tenancy:Mode", "Single"),
            new("Tenancy:DefaultTenantSlug", _options.TenantSlug),
            new("IdentityProvider:Authority", "https://keycloak.test/realms/sgc"),
            new("IdentityProvider:ClientId", "sgc-web"),
            new("IdentityProvider:ClientSecret", "not-a-secret"), // never sent: no test signs in through OpenID Connect
            new("IdentityProvider:Admin:ClientSecret", "not-a-secret"), // never sent: no test calls Keycloak's Admin API through this host
        ]));

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILoggerProvider>();
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestAuthentication>(TestAuthentication.SchemeName, configureOptions: null)
                .AddPolicyScheme(SessionOrTestScheme, displayName: null, options => options.ForwardDefaultSelector = context =>
                    context.Request.Headers.ContainsKey(TestAuthentication.UserHeader) ? TestAuthentication.SchemeName : BffAuthentication.CookieScheme);
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                // The policy scheme stands in for the Host's default, which it reads when a request has no test headers.
                if ((options.DefaultAuthenticateScheme ?? options.DefaultScheme) != BffAuthentication.CookieScheme)
                {
                    throw new InvalidOperationException($"The Host no longer authenticates with {BffAuthentication.CookieScheme} by default: change {nameof(HostFactory)} with it.");
                }

                options.DefaultAuthenticateScheme = SessionOrTestScheme;
            });
            _options.ConfigureServices?.Invoke(services);
        });
    }
}
