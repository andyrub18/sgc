using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Queries;

namespace Sgc.IntegrationTests.Tenancy;

/// <summary>
/// <see cref="ITenancyQueries"/> (task D5): what other modules ask the Tenancy module. <c>tenancy.tenants</c> is global, without row-level security,
/// so the scope's tenant alone picks the row (ADR-0005). Identity's <c>GET /bff/user</c> uses it (<c>CurrentUserTests</c>).
/// </summary>
public sealed class TenancyQueriesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetBranding_ReturnsTheScopesTenantsBranding_AsItIsNow()
    {
        // Two Hosts on one database, each resolving every request to its own tenant. Only acme's branding changes.
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        using (var response = await acme.SendAsync(
                   HttpMethod.Put, "/api/v1/tenant/branding", TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" }))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(new TenantBranding("Organisation démo", "#1d4ed8"), await BrandingAsync(demo));
        Assert.Equal(new TenantBranding("Banque Acme", "#f59e0b"), await BrandingAsync(acme));
    }

    [Fact]
    public async Task GetBranding_WithoutATenant_Throws()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await using var scope = host.CreateScope(tenantId: null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ITenancyQueries>().GetBrandingAsync(Ct));
    }

    [Fact]
    public async Task GetDefaultLocale_ReturnsTheScopesTenantsDefaultLanguage()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await PostgresFixture.ExecuteAsync(demo.Database.Superuser, "UPDATE tenancy.tenants SET default_locale = 'ht' WHERE slug = 'acme'", Ct);

        Assert.Equal("fr", await DefaultLocaleAsync(demo));
        Assert.Equal("ht", await DefaultLocaleAsync(acme));
    }

    [Fact]
    public async Task GetLocales_ReturnsTheScopesTenantsDefaultAndEnabledLanguages()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await PostgresFixture.ExecuteAsync(
            demo.Database.Superuser, "UPDATE tenancy.tenants SET default_locale = 'ht', enabled_locales = ARRAY['ht', 'fr'] WHERE slug = 'acme'", Ct);

        var demoLocales = await LocalesAsync(demo);
        var acmeLocales = await LocalesAsync(acme);

        Assert.Equal("fr", demoLocales.Default);
        Assert.Equal(["fr", "ht", "en"], demoLocales.Enabled);
        Assert.Equal("ht", acmeLocales.Default);
        Assert.Equal(["ht", "fr"], acmeLocales.Enabled);
    }

    [Fact]
    public async Task GetDefaultLocale_WithoutATenant_Throws()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await using var scope = host.CreateScope(tenantId: null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ITenancyQueries>().GetDefaultLocaleAsync(Ct));
    }

    private static async Task<string> DefaultLocaleAsync(ApiHost host)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return await scope.ServiceProvider.GetRequiredService<ITenancyQueries>().GetDefaultLocaleAsync(Ct);
    }

    private static async Task<TenantLocales> LocalesAsync(ApiHost host)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return await scope.ServiceProvider.GetRequiredService<ITenancyQueries>().GetLocalesAsync(Ct);
    }

    private static async Task<TenantBranding> BrandingAsync(ApiHost host)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return await scope.ServiceProvider.GetRequiredService<ITenancyQueries>().GetBrandingAsync(Ct);
    }
}
