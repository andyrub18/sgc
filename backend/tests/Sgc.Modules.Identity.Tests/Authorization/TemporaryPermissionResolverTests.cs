using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Infrastructure.Authorization;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Identity.Tests.Authorization;

/// <summary>
/// The Phase 0 permissions (task D4): <c>sgc-admin</c> holds them all, every signed-in user the catalog's EveryUser ones (ADR-0028; Phase 1 task C1).
/// </summary>
public sealed class TemporaryPermissionResolverTests
{
    private readonly TemporaryPermissionResolver _resolver = new(Catalog());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("tenancy.branding.manage")]
    [InlineData("tenancy.branding.read")]
    [InlineData("audit.read")]
    [InlineData("access.roles.read")]
    [InlineData("documents.versions.read")]
    [InlineData("documents.publish")]
    [InlineData(IdentityPermissions.ManageOwnAccount)]
    public async Task TheAdminRole_HoldsEveryPermission(string permission)
    {
        // Outside the catalog too, as documents.publish: the Host's build refuses an endpoint that requires one.
        Assert.True(await _resolver.HasPermissionAsync(SignedIn("default-roles-sgc-dev", "sgc-admin"), permission, Ct));
    }

    [Theory]
    [InlineData("tenancy.branding.read")]
    [InlineData("organization.read")]
    [InlineData(IdentityPermissions.ManageOwnAccount)]
    public async Task EverySignedInUser_HoldsTheEveryUserPermissions(string permission)
    {
        Assert.True(await _resolver.HasPermissionAsync(SignedIn(), permission, Ct));
    }

    [Theory]
    [InlineData("tenancy.branding.manage")]
    [InlineData("organization.structure.manage")]
    [InlineData("audit.verify")]
    [InlineData("documents.publish")]
    [InlineData("tenancy.branding.reader")]
    [InlineData("identity.users.manage")]
    public async Task ASignedInUser_WithoutTheAdminRole_HoldsNoOtherPermission(string permission)
    {
        // Keycloak's default roles grant nothing in SGC. A name outside the catalog is no user's.
        var user = SignedIn("default-roles-sgc-dev", "offline_access", "uma_authorization");

        Assert.False(await _resolver.HasPermissionAsync(user, permission, Ct));
    }

    [Theory]
    [InlineData("audit.read")]
    [InlineData("access.roles.read")]
    [InlineData("documents.versions.read")]
    [InlineData("audit.entries.read")]
    public async Task ASignedInUser_WithoutTheAdminRole_HoldsNoReadPermissionThatIsntEveryUsers(string permission)
    {
        // ADR-0007 and ADR-0028: the audit log and the roles are read at Tenant scope, a unit's documents on the unit, through a role.
        // Until task C1, every read permission but the audit module's was every user's.
        Assert.False(await _resolver.HasPermissionAsync(SignedIn("default-roles-sgc-dev"), permission, Ct));
    }

    [Theory]
    [InlineData("SGC-ADMIN")]
    [InlineData("sgc-admins")]
    [InlineData("admin")]
    public async Task OnlyTheExactAdminRole_HoldsEveryPermission(string role)
    {
        Assert.False(await _resolver.HasPermissionAsync(SignedIn(role), "tenancy.branding.manage", Ct));
    }

    [Fact]
    public async Task TheAdminRole_CountsOnlyAsARole()
    {
        // The same value in a claim that isn't the identity's role claim, such as a group, grants nothing.
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("groups", "sgc-admin")], "Cookies", "name", "roles"));

        Assert.False(await _resolver.HasPermissionAsync(user, "tenancy.branding.manage", Ct));
    }

    [Theory]
    [InlineData("tenancy.branding.read")]
    [InlineData(IdentityPermissions.ManageOwnAccount)]
    [InlineData("tenancy.branding.manage")]
    public async Task AUserWhoIsntSignedIn_HoldsNoPermission(string permission)
    {
        // Claims without an authentication type: the identity isn't authenticated, even with the admin role.
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity([new Claim("roles", "sgc-admin")], authenticationType: null, "name", "roles"));

        Assert.False(await _resolver.HasPermissionAsync(anonymous, permission, Ct));
        Assert.False(await _resolver.HasPermissionAsync(new ClaimsPrincipal(), permission, Ct));
    }

    [Fact]
    public async Task ListPermissions_GivesTheAdminRoleTheWholeCatalog_AndEveryOtherUserTheEveryUserPermissions()
    {
        Assert.Equal(Catalog().Names, await _resolver.ListPermissionsAsync(SignedIn("sgc-admin"), Ct));
        Assert.Equal(
            [IdentityPermissions.ManageOwnAccount, "organization.read", "tenancy.branding.read"],
            await _resolver.ListPermissionsAsync(SignedIn("default-roles-sgc-dev"), Ct));
        Assert.Empty(await _resolver.ListPermissionsAsync(new ClaimsPrincipal(), Ct));
    }

    [Theory]
    [InlineData("sgc-admin")]
    [InlineData("default-roles-sgc-dev")]
    public async Task ListPermissions_ListsWhatHasPermissionGrants_InTheCatalogsOrder(string role)
    {
        // GET /bff/user asks for the list once (Phase 1 task C5); it must agree with each endpoint's own check.
        var user = SignedIn(role);
        var granted = new List<string>();
        foreach (var permission in Catalog().Names)
        {
            if (await _resolver.HasPermissionAsync(user, permission, Ct))
            {
                granted.Add(permission);
            }
        }

        Assert.Equal(granted, await _resolver.ListPermissionsAsync(user, Ct));
    }

    [Theory]
    [InlineData("sgc-admin")]
    [InlineData("default-roles-sgc-dev")]
    public async Task FindScope_IsTheWholeTenant_ForWhatHasPermissionGrants_AndNowhereOtherwise(string role)
    {
        // No role has a scope in Phase 0 (C6): a permission held is held on every org unit and at the top level.
        var user = SignedIn(role);
        foreach (var permission in Catalog().Names.Append("documents.unknown.manage"))
        {
            var expected = await _resolver.HasPermissionAsync(user, permission, Ct) ? PermissionScope.Tenant : PermissionScope.None;
            Assert.Same(expected, await _resolver.FindScopeAsync(user, permission, Ct));
        }

        Assert.Same(PermissionScope.None, await _resolver.FindScopeAsync(new ClaimsPrincipal(), "organization.read", Ct));
    }

    // Phase 1's names and reaches (§3), and a read of a unit's resources, as Phase 2's documents will have.
    private static PermissionCatalog Catalog()
    {
        using var provider = new ServiceCollection()
            .AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read", "organization.read", IdentityPermissions.ManageOwnAccount)
            .AddPermissions(PermissionReach.Tenant, "tenancy.branding.manage", "audit.read", "audit.verify", "access.roles.read")
            .AddPermissions(PermissionReach.OrgUnit, "organization.structure.manage", "documents.versions.read")
            .BuildServiceProvider();
        return provider.GetRequiredService<PermissionCatalog>();
    }

    // As the session builds it: the ID token's roles claim is the identity's role claim (D2).
    private static ClaimsPrincipal SignedIn(params string[] roles) =>
        new(new ClaimsIdentity([new Claim("sub", "5b1e7a52"), .. roles.Select(role => new Claim("roles", role))], "Cookies", "name", "roles"));
}
