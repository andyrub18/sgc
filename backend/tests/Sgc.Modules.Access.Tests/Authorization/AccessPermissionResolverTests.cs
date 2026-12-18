using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Tests.Authorization;

/// <summary>The cache key of a user's effective assignments (ADR-0007; Phase 1 task C5).</summary>
public sealed class AccessPermissionResolverTests
{
    [Fact]
    public void TheCacheKey_NamesTheTenant_TheUser_AndBothAuthzVersions()
    {
        // ADR-0007's t:{tenant}:authz:{user}:{version}, the version joining Access's and Organization's: another tenant, another user,
        // or a change in either module makes another key.
        var tenant = TenantId.From(Guid.Parse("0193f3c4-5d6e-7f80-9a1b-2c3d4e5f6071"));
        var user = UserId.From(Guid.Parse("0193f3c4-aaaa-7bbb-8ccc-dddddddddddd"));

        Assert.Equal(
            "t:0193f3c4-5d6e-7f80-9a1b-2c3d4e5f6071:authz:0193f3c4-aaaa-7bbb-8ccc-dddddddddddd:12.340",
            AccessPermissionResolver.CacheKey(tenant, user, accessVersion: 12, organizationVersion: 340));
        Assert.NotEqual(AccessPermissionResolver.CacheKey(tenant, user, 1, 23), AccessPermissionResolver.CacheKey(tenant, user, 12, 3));
    }
}
