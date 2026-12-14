using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Infrastructure;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrganizationQueriesTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// Organization's authz version (Phase 1 task B6, ADR-0007): a counter per tenant that each change that can alter an access decision bumps,
/// in the transaction of the change, so that Access's cache of effective assignments never outlives it. A rename doesn't bump it.
/// </summary>
public sealed class AuthzVersionTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachAssignmentStartedEndedOrWithdrawn_EachUnitMoved_AndEachPositionMovedToAnotherUnit_BumpsTheVersion()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var cap = await UnitAsync(host, "CAP");
        var cashier = await PositionAsync(host, branch, "CAI");
        var analyst = await PositionAsync(host, branch, "ANA");
        var marie = await UserAsync(host, "Marie Joseph");
        var version = await VersionAsync(host);
        Assert.Equal(0, version);

        await AssignAsync(host, cashier, marie, startsAt: Past);
        version = await AssertBumpedAsync(host, version);

        // Replacing a primary assignment ends one and starts another, in one save.
        var replacing = await AssignAsync(host, analyst, marie, startsAt: "2026-01-01T00:00:00Z", replacePrimary: true);
        version = await AssertBumpedAsync(host, version);

        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{replacing}/end");
        version = await AssertBumpedAsync(host, version);

        var later = await AssignAsync(host, cashier, await UserAsync(host, "Jean Pierre"), kind: "acting", startsAt: Future);
        version = await AssertBumpedAsync(host, version);

        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{later}/end");
        version = await AssertBumpedAsync(host, version);

        // The branch moves with its positions, so their holders' unit path changes too.
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{branch}/move", new { parentId = cap.Value });
        version = await AssertBumpedAsync(host, version);

        await SendOkAsync(
            host, HttpMethod.Put, $"{Positions}/{cashier}", new { unitId = bank.Value, code = "CAI", title = "Poste CAI", reportsToId = (Guid?)null });
        await AssertBumpedAsync(host, version);
    }

    [Fact]
    public async Task ARename_AChangeThatGivesNoRight_AndARefusedChange_LeaveTheVersion()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var cashier = await PositionAsync(host, branch, "CAI");
        var director = await PositionAsync(host, branch, "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, cashier, marie, startsAt: Past);
        var version = await VersionAsync(host);

        await SendOkAsync(host, HttpMethod.Put, $"{Units}/{branch}", new { code = "PV2", name = "Agence de Pétion-Ville II", type = "Agence" });
        await SendOkAsync(
            host, HttpMethod.Put, $"{Positions}/{cashier}", new { unitId = branch.Value, code = "CAI2", title = "Caissier principal", reportsToId = director.Value });
        await SendOkAsync(host, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
        var closed = await SubUnitAsync(host, branch, "OLD", "Ancien guichet");
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{closed}/archive");
        var former = await PositionAsync(host, branch, "OLD");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{former}/archive");
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{branch}/move", new { parentId = bank.Value });
        await SendConflictAsync(host, HttpMethod.Post, $"{Units}/{bank}/move", new { parentId = branch.Value });
        await SendConflictAsync(host, HttpMethod.Post, $"{Positions}/{cashier}/assignments", new { userId = marie.Value, kind = "acting" });

        Assert.Equal(version, await VersionAsync(host));
    }

    [Fact]
    public async Task TheBump_CommitsAndRollsBackWithItsChange_ARolledBackValueIsNeverUsedAgain_AndASaveOutsideATransactionIsRefused()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, await PositionAsync(host, await UnitAsync(host, "PV"), "CAI"), marie, startsAt: Past);
        var committed = await VersionAsync(host);

        long uncommitted;
        await using (var scope = host.CreateScope(host.TenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await EndAsync(db, assignment, marie);
            await db.SaveChangesAsync(Ct);

            uncommitted = await db.ReadAuthzVersionAsync(Ct);
            Assert.True(uncommitted > committed);
            Assert.Equal(committed, await VersionAsync(host)); // not committed: the change and its version are seen together
        } // disposed without a commit: rolled back

        Assert.Equal(committed, await VersionAsync(host));
        Assert.Single(await AskAsync(host, host.TenantId, queries => queries.FindOpenAssignmentsAsync(marie, Ct)));

        // Outside a transaction, the change would lack the structure lock too: refused, and nothing is saved.
        await using (var scope = host.CreateScope(host.TenantId))
        {
            var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
            await EndAsync(db, assignment, marie);

            Assert.Contains("access decision", Assert.Throws<InvalidOperationException>(() => db.SaveChanges()).Message, StringComparison.Ordinal);
            Assert.Contains(
                "begin one first", (await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct))).Message, StringComparison.Ordinal);
        }

        Assert.Equal(committed, await VersionAsync(host));
        Assert.Single(await AskAsync(host, host.TenantId, queries => queries.FindOpenAssignmentsAsync(marie, Ct)));

        // The next change commits a version that the rolled-back one never had, so nothing cached under that one is ever read.
        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{assignment}/end");
        Assert.True(await VersionAsync(host) > uncommitted);
    }

    private static Task<long> VersionAsync(ApiHost host) => AskAsync(host, host.TenantId, queries => queries.GetAuthzVersionAsync(Ct));

    // The version after a change that bumps it. Its values have gaps, so only their order counts.
    private static async Task<long> AssertBumpedAsync(ApiHost host, long before)
    {
        var after = await VersionAsync(host);
        Assert.True(after > before, $"The version is {after}, and was {before}: the change should have bumped it.");
        return after;
    }

    private static async Task SendConflictAsync(ApiHost host, HttpMethod method, string path, object body)
    {
        using var response = await host.SendAsync(method, path, TestUser.Admin(), body);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // Ends the assignment now, as POST /assignments/{id}/end does, without saving.
    private static async Task EndAsync(OrganizationDbContext db, AssignmentId id, UserId endedBy)
    {
        var assignment = await db.Assignments.SingleAsync(candidate => candidate.Id == id, Ct);
        var position = await db.Positions.SingleAsync(candidate => candidate.Id == assignment.PositionId, Ct);
        var unit = await db.OrgUnits.SingleAsync(candidate => candidate.Id == position.UnitId, Ct);
        Assert.Null(assignment.End(position, unit, "Marie Joseph", endsAt: null, endedBy, TimeProvider.System.GetUtcNow()).Error);
    }
}
