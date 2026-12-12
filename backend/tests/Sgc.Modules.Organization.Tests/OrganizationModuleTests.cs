using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Organization.Tests;

public sealed class OrganizationModuleTests
{
    // Phase 1 §3, written out rather than read from OrganizationPermissions, so that a renamed constant fails here too.
    // A name is what roles store (C2) and what the web app's labels are keyed by (E9). From task C5 on, the reach decides who holds
    // the permission (ADR-0028): organization.import registered as OrgUnit, for one, would let a role on one branch import the whole org chart.
    [Fact]
    public void AddOrganizationModule_RegistersItsFourPermissions_WithTheNamesAndReachOfThePhaseSpec()
    {
        var services = new ServiceCollection().AddOrganizationModule(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<PermissionCatalog>();

        Assert.Equal(
            [
                new PermissionDefinition("organization.assignments.manage", "organization", PermissionReach.OrgUnit),
                new PermissionDefinition("organization.import", "organization", PermissionReach.Tenant),
                new PermissionDefinition("organization.read", "organization", PermissionReach.EveryUser),
                new PermissionDefinition("organization.structure.manage", "organization", PermissionReach.OrgUnit),
            ],
            catalog.Permissions);
    }
}
