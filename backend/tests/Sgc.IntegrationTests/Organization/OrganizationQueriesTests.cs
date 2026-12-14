using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// <see cref="IOrganizationQueries"/> (Phase 1 task B6): what other modules ask the Organization module, in the tenant of the caller's scope,
/// each in one query. Access builds a user's effective assignments from them (ADR-0007), and Identity's users list shows the current positions (D6).
/// </summary>
public sealed class OrganizationQueriesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FindOpenAssignments_IsTheUsersCurrentAndFutureAssignments_WithTheirUnitsPath_ByStart_WithoutEndedOrWithdrawnOnes()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var analyst = await PositionAsync(host, branch, "ANA");
        var cashier = await PositionAsync(host, bank, "CAI");
        var director = await PositionAsync(host, branch, "DIR");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, analyst, marie, startsAt: "2024-01-01T00:00:00Z", endsAt: "2025-01-01T00:00:00Z");
        var future = await AssignAsync(host, director, marie, kind: "acting", startsAt: Future);
        var current = await AssignAsync(host, cashier, marie, startsAt: Past, endsAt: "2031-01-01T00:00:00Z");
        var withdrawn = await AssignAsync(host, teller, marie, kind: "acting", startsAt: "2032-01-01T00:00:00Z");
        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{withdrawn}/end");
        await AssignAsync(host, analyst, await UserAsync(host, "Jean Pierre"));

        var open = await AskAsync(host, host.TenantId, queries => queries.FindOpenAssignmentsAsync(marie, Ct));

        Assert.Equal(
            [
                new OpenAssignment(
                    current, cashier, bank, PathOf(bank), AssignmentKind.Primary, At(Past), At("2031-01-01T00:00:00Z")),
                new OpenAssignment(future, director, branch, PathOf(bank, branch), AssignmentKind.Acting, At(Future), null),
            ],
            open);
        Assert.Empty(await AskAsync(host, host.TenantId, queries => queries.FindOpenAssignmentsAsync(UserId.New(), Ct)));
    }

    [Fact]
    public async Task FindUnits_IsTheTenantsUnitsAmongTheIds_WithTheirPathCodeNameAndStatus_ArchivedOnesToo()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var closed = await SubUnitAsync(host, branch, "OLD", "Ancien guichet");
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{closed}/archive");
        await UnitAsync(host, "CAP");

        var units = await AskAsync(host, host.TenantId, queries => queries.FindUnitsAsync([branch, bank, closed, branch, OrgUnitId.New()], Ct));

        Assert.Equal(
            new Dictionary<OrgUnitId, OrgUnitSummary>
            {
                [bank] = new(bank, "BNK", "Unité BNK", PathOf(bank), IsArchived: false),
                [branch] = new(branch, "PV", "Agence de Pétion-Ville", PathOf(bank, branch), IsArchived: false),
                [closed] = new(closed, "OLD", "Ancien guichet", PathOf(bank, branch, closed), IsArchived: true),
            },
            units);
        Assert.Empty(await AskAsync(host, host.TenantId, queries => queries.FindUnitsAsync([], Ct)));
    }

    [Fact]
    public async Task FindPositions_IsTheTenantsPositionsAmongTheIds_WithTheirUnit_ArchivedOnesToo()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var cashier = await PositionAsync(host, branch, "CAI");
        var director = await PositionAsync(host, bank, "DIR");
        var former = await PositionAsync(host, branch, "OLD");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{former}/archive");
        await PositionAsync(host, branch, "GUI");

        var positions = await AskAsync(
            host, host.TenantId, queries => queries.FindPositionsAsync([cashier, director, former, cashier, PositionId.New()], Ct));

        Assert.Equal(
            new Dictionary<PositionId, PositionSummary>
            {
                [cashier] = new(cashier, "CAI", "Poste CAI", new OrgUnitReference(branch, "PV", "Agence de Pétion-Ville"), IsArchived: false),
                [director] = new(director, "DIR", "Poste DIR", new OrgUnitReference(bank, "BNK", "Unité BNK"), IsArchived: false),
                [former] = new(former, "OLD", "Poste OLD", new OrgUnitReference(branch, "PV", "Agence de Pétion-Ville"), IsArchived: true),
            },
            positions);
        Assert.Empty(await AskAsync(host, host.TenantId, queries => queries.FindPositionsAsync([], Ct)));
    }

    [Fact]
    public async Task FindCurrentPositions_IsWhatEachUserHoldsNow_PrimaryFirst_ThenByStart_LeavingOutUsersWhoHoldNothingNow()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var analyst = await PositionAsync(host, branch, "ANA");
        var cashier = await PositionAsync(host, branch, "CAI");
        var director = await PositionAsync(host, branch, "DIR");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        var jean = await UserAsync(host, "Jean Pierre");
        var paul = await UserAsync(host, "Paul Désir");
        var marieDirector = await AssignAsync(host, director, marie, kind: "acting", startsAt: "2026-01-01T00:00:00Z");
        var marieAnalyst = await AssignAsync(host, analyst, marie, kind: "acting", startsAt: "2024-06-01T00:00:00Z");
        var marieCashier = await AssignAsync(host, cashier, marie, startsAt: Past);
        await AssignAsync(host, teller, marie, kind: "acting", startsAt: Future);
        await AssignAsync(host, teller, marie, kind: "acting", startsAt: "2023-01-01T00:00:00Z", endsAt: "2024-01-01T00:00:00Z");
        var jeanCashier = await AssignAsync(host, cashier, jean, startsAt: Past);
        await AssignAsync(host, director, paul, startsAt: Future);

        var current = await AskAsync(host, host.TenantId, queries => queries.FindCurrentPositionsAsync([marie, jean, paul, jean, UserId.New()], Ct));

        Assert.Equal(new[] { jean.Value, marie.Value }.Order(), current.Keys.Select(user => user.Value).Order());
        Assert.Equal(
            [
                new CurrentPosition(marieCashier, new PositionReference(cashier, "CAI", "Poste CAI"), new OrgUnitReference(branch, "PV", "Unité PV"),
                    AssignmentKind.Primary),
                new CurrentPosition(marieAnalyst, new PositionReference(analyst, "ANA", "Poste ANA"), new OrgUnitReference(branch, "PV", "Unité PV"),
                    AssignmentKind.Acting),
                new CurrentPosition(marieDirector, new PositionReference(director, "DIR", "Poste DIR"), new OrgUnitReference(branch, "PV", "Unité PV"),
                    AssignmentKind.Acting),
            ],
            current[marie]);
        Assert.Equal(
            [new CurrentPosition(jeanCashier, new PositionReference(cashier, "CAI", "Poste CAI"), new OrgUnitReference(branch, "PV", "Unité PV"), AssignmentKind.Primary)],
            current[jean]);
        Assert.Empty(await AskAsync(host, host.TenantId, queries => queries.FindCurrentPositionsAsync([], Ct)));
    }

    [Fact]
    public async Task EveryQuery_StaysInsideTheCallersTenant()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var unit = await UnitAsync(acme, "CAP");
        var position = await PositionAsync(acme, unit, "CAI");
        var user = await UserAsync(acme, "Marie Joseph");
        await AssignAsync(acme, position, user, startsAt: Past);

        Assert.Single(await AskAsync(demo, acme.TenantId, queries => queries.FindOpenAssignmentsAsync(user, Ct)));
        Assert.Empty(await AskAsync(demo, demo.TenantId, queries => queries.FindOpenAssignmentsAsync(user, Ct)));
        Assert.Empty(await AskAsync(demo, demo.TenantId, queries => queries.FindUnitsAsync([unit], Ct)));
        Assert.Empty(await AskAsync(demo, demo.TenantId, queries => queries.FindPositionsAsync([position], Ct)));
        Assert.Empty(await AskAsync(demo, demo.TenantId, queries => queries.FindCurrentPositionsAsync([user], Ct)));
        Assert.True(await AskAsync(demo, acme.TenantId, queries => queries.GetAuthzVersionAsync(Ct)) > 0);
        Assert.Equal(0, await AskAsync(demo, demo.TenantId, queries => queries.GetAuthzVersionAsync(Ct)));
    }

    /// <summary>Asks <see cref="IOrganizationQueries"/> as another module does: in a scope of <paramref name="tenant"/>.</summary>
    internal static async Task<T> AskAsync<T>(ApiHost host, TenantId tenant, Func<IOrganizationQueries, Task<T>> question)
    {
        await using var scope = host.CreateScope(tenant);
        return await question(scope.ServiceProvider.GetRequiredService<IOrganizationQueries>());
    }

    private static DateTimeOffset At(string instant) => DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture);

    /// <summary>A unit's path, from the top: each unit's id as 32 hex digits, separated by dots.</summary>
    private static string PathOf(params OrgUnitId[] units) => string.Join('.', units.Select(unit => unit.Value.ToString("N")));
}
