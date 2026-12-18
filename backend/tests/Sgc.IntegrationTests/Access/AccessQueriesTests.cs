using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts.Queries;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// What the Access module tells other modules (<see cref="IAccessQueries"/>; task C4): whether a user holds the tenant's last Tenant Admin assignment
/// that counts (ADR-0028), which the Identity module asks before it deactivates them (D5).
/// </summary>
public sealed class AccessQueriesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Past = "2025-01-06T08:00:00-05:00";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HoldsLastTenantAdminAssignment_IsTrue_ForTheOnlyActiveUserWhoseAssignmentCounts()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var marie = await UserAsync(host, "Marie Joseph");
        var jean = await UserAsync(host, "Jean Pierre");
        Assert.False(await HoldsLastAsync(host, marie)); // the tenant's administrator holds it (TestUser)

        await GrantAsync(host, tenantAdmin, "user", marie.Value, validFrom: Past);
        await AdminStopsCountingAsync(host);
        await GrantAsync(host, tenantAdmin, "user", jean.Value, validFrom: "2030-01-01T00:00:00Z"); // not started
        await GrantAsync(host, tenantAdmin, "position", (await PositionAsync(host, await UnitAsync(host, "DG"), "DIR")).Value, validFrom: Past);

        Assert.True(await HoldsLastAsync(host, marie));
        Assert.False(await HoldsLastAsync(host, jean));
        Assert.False(await HoldsLastAsync(host, UserId.New()));

        // A second active user who counts: neither holds the last one.
        var rose = await UserAsync(host, "Rose Célestin");
        await GrantAsync(host, tenantAdmin, "user", rose.Value, validFrom: Past);
        Assert.False(await HoldsLastAsync(host, marie));

        // Rose deactivated (D5 will refuse it while she holds the last one): she no longer counts, and Marie holds the last one again.
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{rose}'", Ct);
        Assert.True(await HoldsLastAsync(host, marie));
    }

    [Fact]
    public async Task HoldsLastTenantAdminAssignment_AnswersForTheScopesTenantOnly()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var marie = await UserAsync(demo, "Marie Joseph");
        await GrantAsync(demo, await TenantAdminAsync(demo), "user", marie.Value, validFrom: Past);
        await AdminStopsCountingAsync(demo);
        await GrantAsync(acme, await TenantAdminAsync(acme), "user", (await UserAsync(acme, "Rose Célestin")).Value, validFrom: Past);

        Assert.True(await HoldsLastAsync(demo, marie));
        Assert.False(await HoldsLastAsync(acme, marie));
    }

    private static async Task<bool> HoldsLastAsync(ApiHost host, UserId user)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return await scope.ServiceProvider.GetRequiredService<IAccessQueries>().HoldsLastTenantAdminAssignmentAsync(user, Ct);
    }
}
