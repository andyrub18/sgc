using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The Host refuses to start with sign-in settings that can't work or aren't safe (task D2): the <c>IdentityProvider</c> and <c>Bff</c> sections,
/// and the invitations' lifetime (Phase 1 task D3).
/// Nothing here reaches a provider or a database: startup stops first.
/// </summary>
public sealed class BffSettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Dictionary<string, string?> _valid = new()
    {
        ["IdentityProvider:Authority"] = "https://id.example.test/realms/sgc",
        ["IdentityProvider:ClientId"] = "sgc-web",
        ["IdentityProvider:ClientSecret"] = "secret",
        ["IdentityProvider:Admin:ClientSecret"] = "admin-secret",
        ["Bff:PublicOrigin"] = "https://sgc.example.test",
    };

    [Fact]
    public async Task TheHost_Starts_WithValidSettings()
    {
        await using var app = Build(Environments.Production, _valid);
        await app.StartAsync(Ct);
        await app.StopAsync(Ct);
    }

    [Theory]
    [InlineData("IdentityProvider:Authority", null, "IdentityProvider:Authority must be an absolute URL.")]
    [InlineData("IdentityProvider:Authority", "/realms/sgc", "IdentityProvider:Authority must be an absolute URL.")]
    [InlineData("IdentityProvider:Authority", "http://id.example.test/realms/sgc", "IdentityProvider:Authority must use HTTPS outside Development.")]
    [InlineData("IdentityProvider:ClientId", "", "IdentityProvider:ClientId is required.")]
    [InlineData("IdentityProvider:ClientSecret", null, "IdentityProvider:ClientSecret is required.")]

    // Phase 1 task D2 (ADR-0027): the invitations call the realm's Admin API as the client sgc-admin-api, whose secret is checked at startup.
    [InlineData("IdentityProvider:Admin:ClientId", "", "IdentityProvider:Admin:ClientId is required.")]
    [InlineData("IdentityProvider:Admin:ClientSecret", null, "IdentityProvider:Admin:ClientSecret is required.")]
    [InlineData("IdentityProvider:Admin:ClientSecret", " ", "IdentityProvider:Admin:ClientSecret is required.")]
    [InlineData("Bff:PublicOrigin", "http://localhost:3000/app", "Bff:PublicOrigin must be an http or https origin")]
    [InlineData("Bff:PublicOrigin", "localhost:3000", "Bff:PublicOrigin must be an http or https origin")]
    [InlineData("Bff:PublicOrigin", "ftp://localhost", "Bff:PublicOrigin must be an http or https origin")]
    [InlineData("Bff:PublicOrigin", "http://sgc.example.test", "Bff:PublicOrigin must use HTTPS outside Development.")]
    [InlineData("Bff:SessionIdleTimeout", "13:00:00", "Bff:SessionIdleTimeout must be positive and no longer than Bff:SessionAbsoluteTimeout.")]
    [InlineData("Bff:SessionIdleTimeout", "00:00:00", "Bff:SessionIdleTimeout must be positive and no longer than Bff:SessionAbsoluteTimeout.")]

    // Phase 1 task D3: Keycloak takes the link's lifespan as a number of seconds that fits an int.
    [InlineData("Identity:InvitationLifetime", "00:00:00", "Identity:InvitationLifetime must be at least 1 second")]
    [InlineData("Identity:InvitationLifetime", "00:00:00.999", "Identity:InvitationLifetime must be at least 1 second")]
    [InlineData("Identity:InvitationLifetime", "24855.03:14:08", "Identity:InvitationLifetime must be at least 1 second")]
    public async Task TheHost_RefusesToStart_WithAnInvalidSetting(string key, string? value, string message)
    {
        await using var app = Build(Environments.Production, new(_valid) { [key] = value });

        var failure = await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync(Ct));

        Assert.Contains(failure.Failures, line => line.StartsWith(message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("00:00:01")]
    [InlineData("24855.03:14:07")]
    public async Task TheHost_Starts_WithAnInvitationLifetimeOf1SecondTo2147483647(string lifetime)
    {
        await using var app = Build(Environments.Production, new(_valid) { ["Identity:InvitationLifetime"] = lifetime });
        await app.StartAsync(Ct);
        await app.StopAsync(Ct);
    }

    // Signing in works with any OpenID Connect provider through configuration alone (ADR-0006). Inviting needs Keycloak's Admin API (ADR-0027),
    // so the port then fails every call, with an error in the log, rather than the Host refusing to start (Phase 1 task D2).
    [Fact]
    public async Task TheHost_Starts_WithAnotherOpenIdConnectProvider_AndItsAdminPortFailsEveryCall()
    {
        await using var app = Build(Environments.Production, new(_valid) { ["IdentityProvider:Authority"] = "https://login.example.test/tenant/v2.0" });

        await app.StartAsync(Ct);
        await using var scope = app.Services.CreateAsyncScope();

        Assert.IsType<UnsupportedIdentityProviderAdmin>(scope.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>());
        await app.StopAsync(Ct);
    }

    // Keycloak and Vite run over plain HTTP on localhost in development (task D1).
    [Fact]
    public async Task TheHost_AcceptsHttpAddresses_InDevelopment()
    {
        await using var app = Build(Environments.Development, new(_valid)
        {
            ["IdentityProvider:Authority"] = "http://localhost:8180/realms/sgc-dev",
            ["Bff:PublicOrigin"] = "http://localhost:3000/",
        });

        await app.StartAsync(Ct);
        await app.StopAsync(Ct);
    }

    private static WebApplication Build(string environment, Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddIdentityModule(builder.Configuration).AddScoped<ITenancyQueries, UnusedTenancyQueries>();

        // In Development, Identity's seeder adds its users to the development tenant (Phase 1 task D1), and a Host without that tenant
        // refuses to start (A2). This Host has no database: only its settings are under test.
        builder.Services.Remove(builder.Services.Single(descriptor => descriptor.ImplementationType == typeof(DevelopmentTenantSeeding)));
        return builder.Build();
    }
}
