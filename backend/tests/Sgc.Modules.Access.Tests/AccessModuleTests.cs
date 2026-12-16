using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Tests;

public sealed class AccessModuleTests
{
    // Phase 1 §3, written out rather than read from AccessPermissions, so that a renamed constant fails here too.
    // A name is what roles store (C2) and what the web app's labels are keyed by (E9). From task C5 on, the reach decides who holds
    // the permission (ADR-0028): access.assignments.manage registered as OrgUnit, for one, would let a role on one branch give Tenant Admin.
    [Fact]
    public void AddAccessModule_RegistersItsThreePermissions_WithTheNamesAndReachOfThePhaseSpec()
    {
        var services = new ServiceCollection().AddAccessModule(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<PermissionCatalog>();

        Assert.Equal(
            [
                new PermissionDefinition("access.assignments.manage", "access", PermissionReach.Tenant),
                new PermissionDefinition("access.roles.manage", "access", PermissionReach.Tenant),
                new PermissionDefinition("access.roles.read", "access", PermissionReach.Tenant),
            ],
            catalog.Permissions);
    }
}
