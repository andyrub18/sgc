using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Infrastructure;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// Access's authz version (Phase 1 task C4, ADR-0007), as Organization's (B6): a counter per tenant that each change that can alter an access decision
/// bumps, in the transaction of the change, so that the cache of effective assignments (C5) never outlives it. A role's rename doesn't bump it.
/// </summary>
public sealed class AccessAuthzVersionTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string AuditRead = "audit.read";

    private const string AuditVerify = "audit.verify";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachGrant_EachChangeOfAnEnd_EachRevoke_AndEachChangeOfARolesPermissions_BumpsTheVersion()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var version = await VersionAsync(host);

        var assignment = await GrantAsync(host, auditor, "user", marie.Value);
        version = await AssertBumpedAsync(host, version);

        await ChangeEndAsync(host, assignment, "2030-01-01T00:00:00Z");
        version = await AssertBumpedAsync(host, version);

        await RevokeAsync(host, assignment);
        version = await AssertBumpedAsync(host, version);

        await SendAsync(host, HttpMethod.Put, $"{Roles}/{auditor}", new { name = "Auditeur", description = "Rôle Auditeur", permissions = new[] { AuditRead, AuditVerify }, version = await RoleVersionAsync(host, auditor) });
        await AssertBumpedAsync(host, version);
    }

    [Fact]
    public async Task ARoleCreatedRenamedOrDeleted_AChangeThatChangesNothing_AndARefusedWrite_LeaveTheVersion()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var tenantAdmin = await TenantAdminAsync(host);
        var marie = await UserAsync(host, "Marie Joseph");
        var maries = await GrantAsync(host, tenantAdmin, "user", marie.Value, validFrom: "2025-01-06T08:00:00-05:00");
        await AdminStopsCountingAsync(host);
        var version = await VersionAsync(host);

        var other = await RoleAsync(host, "Gestionnaire");
        await SendAsync(host, HttpMethod.Put, $"{Roles}/{auditor}", new { name = "Contrôle interne", description = "Lit", permissions = new[] { AuditRead }, version = await RoleVersionAsync(host, auditor) });
        await SendAsync(host, HttpMethod.Delete, $"{Roles}/{other}", body: null);
        await ChangeEndAsync(host, maries, validTo: null); // its end already
        using var lastAdmin = await host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{maries}/revoke", TestUser.Admin());
        Assert.Equal(HttpStatusCode.Conflict, lastAdmin.StatusCode);

        Assert.Equal(version, await VersionAsync(host));
    }

    [Fact]
    public async Task TheBump_CommitsAndRollsBackWithItsChange_AndASaveOutsideATransactionIsRefused()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var assignment = await GrantAsync(host, auditor, "user", (await UserAsync(host, "Marie Joseph")).Value);
        var committed = await VersionAsync(host);

        long uncommitted;
        await using (var scope = host.CreateScope(host.TenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<AccessDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await RenameRolePermissionsAsync(db, auditor);
            await db.SaveChangesAsync(Ct);

            uncommitted = await db.ReadAuthzVersionAsync(Ct);
            Assert.True(uncommitted > committed);
            Assert.Equal(committed, await VersionAsync(host)); // not committed: the change and its version are seen together
        } // disposed without a commit: rolled back

        Assert.Equal(committed, await VersionAsync(host));

        await using (var scope = host.CreateScope(host.TenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<AccessDbContext>();
            await RenameRolePermissionsAsync(db, auditor);

            Assert.Contains("access decision", Assert.Throws<InvalidOperationException>(() => db.SaveChanges()).Message, StringComparison.Ordinal);
            Assert.Contains(
                "begin one first", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct))).Message, StringComparison.Ordinal);
        }

        Assert.Equal(committed, await VersionAsync(host));

        // The next change commits a version that the rolled-back one never had.
        await RevokeAsync(host, assignment);
        Assert.True(await VersionAsync(host) > uncommitted);
    }

    // The current tenant's version, read as Access will read it (C5).
    private static async Task<long> VersionAsync(ApiHost host)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return await scope.ServiceProvider.GetRequiredService<AccessDbContext>().ReadAuthzVersionAsync(Ct);
    }

    // The version after a change that bumps it. Its values have gaps, so only their order counts.
    private static async Task<long> AssertBumpedAsync(ApiHost host, long before)
    {
        var after = await VersionAsync(host);
        Assert.True(after > before, $"The version is {after}, and was {before}: the change should have bumped it.");
        return after;
    }

    // Gives the role audit.verify too, as PUT /roles/{id} does, without saving.
    private static async Task RenameRolePermissionsAsync(AccessDbContext db, RoleId id)
    {
        var role = await db.Roles.SingleAsync(candidate => candidate.Id == id, Ct);
        Assert.Null(role.Change("Auditeur", "", [AuditRead, AuditVerify], [AuditRead, AuditVerify], stale: false, nameTaken: false, UserId.New(), TimeProvider.System.GetUtcNow()).Error);
    }

    private static async Task SendAsync(ApiHost host, HttpMethod method, string path, object? body)
    {
        using var response = await host.SendAsync(method, path, TestUser.Admin(), body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
    }
}
