using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Shared.Infrastructure.Security;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// <c>GET /api/v1/access/permissions</c> (Phase 1 task C1): the permission catalog, every permission with its module and its reach (ADR-0028),
/// for those who hold <c>access.roles.read</c>. The real Host's whole catalog is in <c>HostServicesTests</c>.
/// </summary>
public sealed class ListPermissionsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Permissions = "/api/v1/access/permissions";

    [Fact]
    public async Task ListPermissions_IsEveryPermissionOfTheCatalog_ByName_WithItsModuleAndReach()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, Permissions, TestUser.Admin());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = PermissionFields(await ReadJsonAsync(response));
        await using var scope = host.CreateScope(tenantId: null);
        Assert.Equal(Expected(scope.ServiceProvider.GetRequiredService<PermissionCatalog>()), items);

        // The reach as its name, in camelCase: each of the three, from the modules this host runs, Access's own included.
        Assert.Contains(("access.roles.read", "access", "tenant"), items);
        Assert.Contains(("organization.structure.manage", "organization", "orgUnit"), items);
        Assert.Contains(("organization.read", "organization", "everyUser"), items);
    }

    [Fact]
    public async Task WithoutThePermission403_AndWithoutASession401()
    {
        await using var host = await ApiHost.StartAsync(roles);

        // access.roles.read has Tenant reach: a user without a role doesn't hold it, as they hold organization.read (EveryUser).
        using var reader = await host.SendAsync(HttpMethod.Get, Permissions, TestUser.Reader());
        using var anonymous = await host.SendAsync(HttpMethod.Get, Permissions, user: null);

        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(reader, 403)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
    }

    internal static List<(string? Name, string? Module, string? Reach)> PermissionFields(JsonElement catalog) =>
    [
        .. catalog.GetProperty("items").EnumerateArray().Select(permission => (
            permission.GetProperty("name").GetString(),
            permission.GetProperty("module").GetString(),
            permission.GetProperty("reach").GetString())),
    ];

    /// <summary>The catalog as the API writes it: each reach as its name in camelCase.</summary>
    internal static List<(string? Name, string? Module, string? Reach)> Expected(PermissionCatalog catalog) =>
    [
        .. catalog.Permissions.Select(permission =>
            ((string?)permission.Name, (string?)permission.Module, (string?)JsonNamingPolicy.CamelCase.ConvertName(permission.Reach.ToString()))),
    ];
}
