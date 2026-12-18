using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Infrastructure;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.PositionsTests;
using static Sgc.IntegrationTests.Organization.UnitChecksTests;

namespace Sgc.IntegrationTests.Tenancy;

/// <summary>
/// <c>GET</c> and <c>PUT /api/v1/tenant/branding</c> (task E2): every signed-in user reads the request's tenant's branding,
/// and only a user with <c>tenancy.branding.manage</c> at Tenant scope (Tenant Admin's: <c>TestUser.Admin()</c>) changes it.
/// </summary>
public sealed class BrandingTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Path = "/api/v1/tenant/branding";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_ReturnsTheRequestsTenantsBranding_ToEverySignedInUser()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, Path, TestUser.Reader());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Organisation démo", "#1d4ed8"), Branding(await ReadJsonAsync(response)));
    }

    [Fact]
    public async Task Put_ByAnAdministrator_SavesTheTrimmedNameAndTheLowercaseColor_AndReturnsThem()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "  Banque Acme  ", accentColor = "#F59E0B" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Banque Acme", "#f59e0b"), Branding(await ReadJsonAsync(response)));
        Assert.Equal(("Banque Acme", "#f59e0b"), await StoredBrandingAsync(host.Database, "demo"));

        using var read = await host.SendAsync(HttpMethod.Get, Path, TestUser.Reader());
        Assert.Equal(("Banque Acme", "#f59e0b"), Branding(await ReadJsonAsync(read)));
    }

    [Fact]
    public async Task Put_WithoutThePermission_Gets403WithItsCode_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Put, Path, TestUser.Reader(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });

        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        Assert.Equal(("Organisation démo", "#1d4ed8"), await StoredBrandingAsync(host.Database, "demo"));
    }

    // The branding is the whole tenant's: tenancy.branding.manage has Tenant reach (ADR-0028), so a role assigned on a unit doesn't give it,
    // even with its sub-units, and the same role at Tenant scope does (Phase 1 task C7).
    [Fact]
    public async Task Put_ByARoleAssignedOnAUnit_Gets403WithItsCode_AndChangesNothing_ButAtTenantScopeSaves()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var unit = await UnitAsync(host, "DG");
        var onUnit = await ManagerAsync(host, unit, includeSubUnits: true, TenancyPermissions.BrandingManage);
        var onTenant = await ManagerAsync(host, unit: null, includeSubUnits: false, TenancyPermissions.BrandingManage);

        using var refused = await host.SendAsync(HttpMethod.Put, Path, onUnit, new { displayName = "Banque Acme", accentColor = "#f59e0b" });

        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(refused, 403)).GetProperty("code").GetString());
        Assert.Equal(("Organisation démo", "#1d4ed8"), await StoredBrandingAsync(host.Database, "demo"));

        using var saved = await host.SendAsync(HttpMethod.Put, Path, onTenant, new { displayName = "Banque Acme", accentColor = "#f59e0b" });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(("Banque Acme", "#f59e0b"), await StoredBrandingAsync(host.Database, "demo"));
    }

    [Fact]
    public async Task WithoutASession_BothGet401_EvenWithoutTheCsrfHeader()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var get = await host.SendAsync(HttpMethod.Get, Path, user: null);
        using var getWithoutCsrf = await host.SendAsync(HttpMethod.Get, Path, user: null, csrf: false);
        using var put = await host.SendAsync(HttpMethod.Put, Path, user: null, new { displayName = "Banque Acme", accentColor = "#f59e0b" });
        using var putWithoutCsrf = await host.SendAsync(
            HttpMethod.Put, Path, user: null, new { displayName = "Banque Acme", accentColor = "#f59e0b" }, csrf: false);

        Assert.Equal("http.unauthorized", (await ReadProblemAsync(get, 401)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(getWithoutCsrf, 401)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(put, 401)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(putWithoutCsrf, 401)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task WithoutTheCsrfHeader_BothGet403_AndPutChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var get = await host.SendAsync(HttpMethod.Get, Path, TestUser.Reader(), csrf: false);
        using var put = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" }, csrf: false);

        Assert.Equal("csrf.header_missing", (await ReadProblemAsync(get, 403)).GetProperty("code").GetString());
        Assert.Equal("csrf.header_missing", (await ReadProblemAsync(put, 403)).GetProperty("code").GetString());
        Assert.Equal(("Organisation démo", "#1d4ed8"), await StoredBrandingAsync(host.Database, "demo"));
    }

    [Fact]
    public async Task Put_RefusesAnInvalidBranding_With400AndAFieldCodeEach_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var invalid = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = " A ", accentColor = "#777777" });
        using var missing = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { });
        using var control = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Ac\u0000me", accentColor = "#1d4ed8" });

        Assert.Equal(
            [("accentColor", "tenancy.branding.accent_color_low_contrast"), ("displayName", "validation.length")],
            FieldCodes(await ReadProblemAsync(invalid, 400)));
        Assert.Equal(
            [("accentColor", "validation.required"), ("displayName", "validation.required")],
            FieldCodes(await ReadProblemAsync(missing, 400)));

        // Postgres can't store a NUL in text: without the check, the save would fail with a 500.
        Assert.Equal([("displayName", "validation.format")], FieldCodes(await ReadProblemAsync(control, 400)));
        Assert.Equal(("Organisation démo", "#1d4ed8"), await StoredBrandingAsync(host.Database, "demo"));
    }

    [Fact]
    public async Task EachHostReadsAndChangesOnlyItsOwnTenant()
    {
        // Two Hosts on one database, each resolving every request to its own tenant (Tenancy:Mode=Single).
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });

        using var response = await acme.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("Banque Acme", "#f59e0b"), await StoredBrandingAsync(demo.Database, "acme"));
        Assert.Equal(("Organisation démo", "#1d4ed8"), await StoredBrandingAsync(demo.Database, "demo"));

        // Each Host reads its own tenant's row, whatever the order of the rows.
        using var readDemo = await demo.SendAsync(HttpMethod.Get, Path, TestUser.Reader());
        using var readAcme = await acme.SendAsync(HttpMethod.Get, Path, TestUser.Reader());
        Assert.Equal(("Organisation démo", "#1d4ed8"), Branding(await ReadJsonAsync(readDemo)));
        Assert.Equal(("Banque Acme", "#f59e0b"), Branding(await ReadJsonAsync(readAcme)));
    }

    [Fact]
    public async Task Put_WhenAnotherSaveChangesTheBrandingMeanwhile_Gets409_AndKeepsTheOtherChange()
    {
        var database = await roles.CreateDatabaseAsync(Ct);

        // Another administrator's save lands between this request's read and its write.
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions
        {
            Database = database,
            ConfigureServices = services => services.ConfigureDbContext<TenancyDbContext>(
                options => options.AddInterceptors(new ConcurrentBrandingChange(database.Superuser))),
        });

        using var response = await host.SendAsync(HttpMethod.Put, Path, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });

        Assert.Equal("tenancy.branding.concurrent_change", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        Assert.Equal(("Changé entre-temps", "#1d4ed8"), await StoredBrandingAsync(database, "demo"));
    }

    private static (string? DisplayName, string? AccentColor) Branding(System.Text.Json.JsonElement branding) =>
        (branding.GetProperty("displayName").GetString(), branding.GetProperty("accentColor").GetString());

    private static List<(string Field, string? Code)> FieldCodes(System.Text.Json.JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    private static async Task<(string DisplayName, string AccentColor)> StoredBrandingAsync(TestDatabase database, string slug) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            database.Superuser,
            $"SELECT display_name, accent_color FROM tenancy.tenants WHERE slug = '{slug}'",
            reader => (reader.GetString(0), reader.GetString(1)),
            Ct));

    /// <summary>Changes the branding on another connection just before the request's own save writes it.</summary>
    private sealed class ConcurrentBrandingChange(string connectionString) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await PostgresFixture.ExecuteAsync(connectionString, "UPDATE tenancy.tenants SET display_name = 'Changé entre-temps'", cancellationToken);
            return result;
        }
    }
}
