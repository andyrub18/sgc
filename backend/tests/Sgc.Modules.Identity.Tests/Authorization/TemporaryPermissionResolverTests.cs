using System.Security.Claims;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Infrastructure.Authorization;

namespace Sgc.Modules.Identity.Tests.Authorization;

/// <summary>
/// The Phase 0 permissions (task D4): <c>sgc-admin</c> holds them all, every signed-in user the read ones (not the audit log's) and their own account.
/// </summary>
public sealed class TemporaryPermissionResolverTests
{
    private readonly TemporaryPermissionResolver _resolver = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("tenancy.branding.manage")]
    [InlineData("tenancy.branding.read")]
    [InlineData("documents.publish")]
    [InlineData("audit.read")]
    [InlineData(IdentityPermissions.ManageOwnAccount)]
    public async Task TheAdminRole_HoldsEveryPermission(string permission)
    {
        Assert.True(await _resolver.HasPermissionAsync(SignedIn("default-roles-sgc-dev", "sgc-admin"), permission, Ct));
    }

    [Theory]
    [InlineData("tenancy.branding.read")]
    [InlineData("documents.versions.read")]
    [InlineData(IdentityPermissions.ManageOwnAccount)]
    public async Task EverySignedInUser_HoldsTheReadPermissions_AndTheirOwnAccount(string permission)
    {
        Assert.True(await _resolver.HasPermissionAsync(SignedIn(), permission, Ct));
    }

    [Theory]
    [InlineData("tenancy.branding.manage")]
    [InlineData("documents.publish")]
    [InlineData("tenancy.branding.reader")]
    [InlineData("tenancy.read_only.manage")]
    [InlineData("identity.users.manage")]
    [InlineData("audit.verify")]
    public async Task ASignedInUser_WithoutTheAdminRole_HoldsNoOtherPermission(string permission)
    {
        // Keycloak's default roles grant nothing in SGC.
        var user = SignedIn("default-roles-sgc-dev", "offline_access", "uma_authorization");

        Assert.False(await _resolver.HasPermissionAsync(user, permission, Ct));
    }

    [Theory]
    [InlineData("audit.read")]
    [InlineData("audit.entries.read")]
    public async Task ASignedInUser_WithoutTheAdminRole_CantReadTheAuditLog(string permission)
    {
        // ADR-0007: the Auditor role adds audit.read to a read-only role.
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

    // As the session builds it: the ID token's roles claim is the identity's role claim (D2).
    private static ClaimsPrincipal SignedIn(params string[] roles) =>
        new(new ClaimsIdentity([new Claim("sub", "5b1e7a52"), .. roles.Select(role => new Claim("roles", role))], "Cookies", "name", "roles"));
}
