using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.IntegrationTests.Access;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// Organization's writes check the permission on the units they touch (ADR-0007; Phase 1 task C6), decided by the Access module's resolver
/// from real role assignments: a role on one branch changes that branch and its sub-units, and gets 403 elsewhere. <c>GET /units</c> tells
/// what the writes allow, and a refusal is logged with its reason.
/// </summary>
public sealed class UnitChecksTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Structure = "organization.structure.manage";

    private const string AssignmentsManage = "organization.assignments.manage";

    private const string PermissionMissing = "authorization.permission_missing";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DoneWhen_ARoleOnOneBranch_ChangesThatBranchAndItsSubUnits_AndGets403OnASibling()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);

        Assert.Equal(HttpStatusCode.OK, await ChangeUnitAsync(host, marie, tree.Branch, "Agence PV"));
        Assert.Equal(HttpStatusCode.OK, await ChangeUnitAsync(host, marie, tree.Team, "Caisse PV"));
        await AssertRefusedAsync(ChangeUnitAsync(host, marie, tree.Sibling, "Agence du Cap"));
        await AssertRefusedAsync(ChangeUnitAsync(host, marie, tree.SiblingTeam, "Caisse du Cap"));
        await AssertRefusedAsync(ChangeUnitAsync(host, marie, tree.Bank, "Banque"));

        // A refusal changes nothing.
        var names = Items(await ReadAsync(host, Units)).ToDictionary(unit => unit.GetProperty("id").GetGuid(), unit => unit.GetProperty("name").GetString());
        Assert.Equal(
            ["Agence PV", "Caisse PV", "Agence du Cap-Haïtien", "Caisse du Cap-Haïtien", "Unité BNK"],
            [names[tree.Branch.Value], names[tree.Team.Value], names[tree.Sibling.Value], names[tree.SiblingTeam.Value], names[tree.Bank.Value]]);
    }

    [Fact]
    public async Task CreatingAUnit_NeedsThePermissionOnItsParent_AndATopLevelUnit_AtTenantScope()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);
        var jean = await ManagerAsync(host, unit: null, includeSubUnits: false, Structure);

        Assert.Equal(HttpStatusCode.Created, await CreateUnitAsync(host, marie, "PV-1", tree.Branch));
        Assert.Equal(HttpStatusCode.Created, await CreateUnitAsync(host, marie, "CAI-1", tree.Team));
        await AssertRefusedAsync(CreateUnitAsync(host, marie, "CAP-1", tree.Sibling));
        await AssertRefusedAsync(CreateUnitAsync(host, marie, "BNK-1", tree.Bank));
        await AssertRefusedAsync(CreateUnitAsync(host, marie, "TOP-1", parent: null));

        // A parent that doesn't exist is a 404, not a 403 for the top level.
        Assert.Equal(HttpStatusCode.NotFound, await CreateUnitAsync(host, marie, "PV-2", OrgUnitId.New()));

        // At Tenant scope, the top level too.
        Assert.Equal(HttpStatusCode.Created, await CreateUnitAsync(host, jean, "TOP-2", parent: null));
        Assert.Equal(HttpStatusCode.Created, await CreateUnitAsync(host, jean, "CAP-2", tree.Sibling));
    }

    [Fact]
    public async Task MovingAUnit_NeedsThePermissionOnBothParents_AndTheTopLevel_AtTenantScope()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var desk = await SubUnitAsync(host, tree.Branch, "GUI", "Guichet");
        var other = await UnitAsync(host, "AUT");
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);
        var jean = await ManagerAsync(host, unit: null, includeSubUnits: false, Structure);

        // Within the branch: both parents are hers.
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(host, marie, tree.Team, desk));

        // Out of it, into it, from the top, to the top: one parent isn't, or the top level needs Tenant scope.
        await AssertRefusedAsync(MoveAsync(host, marie, tree.Team, tree.Sibling));
        await AssertRefusedAsync(MoveAsync(host, marie, tree.SiblingTeam, tree.Branch));
        await AssertRefusedAsync(MoveAsync(host, marie, other, tree.Branch));
        await AssertRefusedAsync(MoveAsync(host, marie, tree.Team, parent: null));
        Assert.Equal(desk.Value, ParentOf(await GetUnitAsync(host, tree.Team)));
        Assert.Null(ParentOf(await GetUnitAsync(host, other)));

        // A unit or a parent that doesn't exist is a 404, not a 403.
        Assert.Equal(HttpStatusCode.NotFound, await MoveAsync(host, marie, tree.Team, OrgUnitId.New()));
        Assert.Equal(HttpStatusCode.NotFound, await MoveAsync(host, marie, OrgUnitId.New(), tree.Branch));

        Assert.Equal(HttpStatusCode.OK, await MoveAsync(host, jean, tree.Team, parent: null));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(host, jean, tree.Team, tree.Sibling));
        await AssertRefusedAsync(MoveAsync(host, marie, tree.Team, tree.Branch));
    }

    [Fact]
    public async Task MovingAUnit_NeedsThePermissionOnTheUnitItself_Too()
    {
        // Project owner, 2026-12-18: a role on the two parents alone, without their sub-units, doesn't carry a sub-unit it can't change.
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: false, Structure);
        var jean = await ManagerAsync(host, tree.Branch, includeSubUnits: false, Structure);
        var role = await Access.RolesTests.RoleAsync(host, "Structure du Cap", Structure);
        foreach (var (user, unit) in new[] { (marie, tree.Sibling), (jean, tree.Sibling), (jean, tree.Team) })
        {
            await Access.RoleAssignmentsTests.GrantAsync(host, role, "user", user.Id.Value, unit, validFrom: Past);
        }

        await AssertRefusedAsync(MoveAsync(host, marie, tree.Team, tree.Sibling));
        Assert.Equal(tree.Branch.Value, ParentOf(await GetUnitAsync(host, tree.Team)));
        Assert.Equal(HttpStatusCode.OK, await MoveAsync(host, jean, tree.Team, tree.Sibling));
    }

    [Fact]
    public async Task ArchivingAUnit_AndGivingItAHead_NeedThePermissionOnTheUnit()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var emptyHere = await SubUnitAsync(host, tree.Team, "VID", "Vide");
        var emptyThere = await SubUnitAsync(host, tree.SiblingTeam, "VID-CAP", "Vide du Cap");
        var head = await PositionAsync(host, tree.Team, "CHEF");
        var headThere = await PositionAsync(host, tree.SiblingTeam, "CHEF-CAP");
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);

        Assert.Equal(HttpStatusCode.OK, await SendAsync(host, marie, HttpMethod.Post, $"{Units}/{emptyHere}/archive"));
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, $"{Units}/{emptyThere}/archive"));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(host, marie, HttpMethod.Put, $"{Units}/{tree.Team}/head", new { positionId = head.Value }));
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Put, $"{Units}/{tree.SiblingTeam}/head", new { positionId = headThere.Value }));

        Assert.Equal("active", (await GetUnitAsync(host, emptyThere)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task APosition_NeedsThePermissionOnItsUnit_AndOnBothUnits_WhenItChangesUnit()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var here = await PositionAsync(host, tree.Team, "CAI-1");
        var there = await PositionAsync(host, tree.SiblingTeam, "CAP-1");
        var leaving = await PositionAsync(host, tree.Team, "CAI-2");
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);

        Assert.Equal(HttpStatusCode.Created, await SendAsync(host, marie, HttpMethod.Post, Positions, new { unitId = tree.Team.Value, code = "NEW", title = "Nouveau" }));
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, Positions, new { unitId = tree.Sibling.Value, code = "NEW-CAP", title = "Nouveau" }));

        Assert.Equal(HttpStatusCode.OK, await ChangePositionAsync(host, marie, here, tree.Branch, "CAI-1"));
        await AssertRefusedAsync(ChangePositionAsync(host, marie, leaving, tree.Sibling, "CAI-2"));
        await AssertRefusedAsync(ChangePositionAsync(host, marie, there, tree.SiblingTeam, "CAP-9"));
        await AssertRefusedAsync(ChangePositionAsync(host, marie, there, tree.Team, "CAP-1"));

        Assert.Equal(HttpStatusCode.OK, await SendAsync(host, marie, HttpMethod.Post, $"{Positions}/{leaving}/archive"));
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, $"{Positions}/{there}/archive"));
    }

    [Fact]
    public async Task AnAssignment_NeedsThePermissionOnItsPositionsUnit()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var here = await PositionAsync(host, tree.Team, "CAI-1");
        var there = await PositionAsync(host, tree.SiblingTeam, "CAP-1");
        var rose = await UserAsync(host, "Rose Célestin");
        var paul = await UserAsync(host, "Paul Étienne");
        var paulThere = await AssignAsync(host, there, paul, startsAt: Past);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, AssignmentsManage);

        using var started = await host.SendAsync(HttpMethod.Post, $"{Positions}/{here}/assignments", marie, new { userId = rose.Value, kind = "primary" });
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        var roseHere = (await ReadJsonAsync(started)).GetProperty("id").GetGuid();
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, $"{Positions}/{there}/assignments", new { userId = rose.Value, kind = "acting" }));

        Assert.Equal(HttpStatusCode.OK, await SendAsync(host, marie, HttpMethod.Post, $"{Assignments}/{roseHere}/end"));
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, $"{Assignments}/{paulThere}/end"));

        // The structure isn't hers: a role gives what it lists.
        await AssertRefusedAsync(ChangeUnitAsync(host, marie, tree.Team, "Caisse"));
    }

    [Fact]
    public async Task ReplacingAPrimaryAssignment_NeedsThePermissionOnTheReplacedPositionsUnit_Too()
    {
        // Project owner, 2026-12-18: replacing ends the other assignment, as a move leaves a parent.
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var here = await PositionAsync(host, tree.Team, "CAI-1");
        var nextDoor = await PositionAsync(host, tree.Branch, "PV-1");
        var there = await PositionAsync(host, tree.SiblingTeam, "CAP-1");
        var jean = await UserAsync(host, "Jean Pierre");
        var rose = await UserAsync(host, "Rose Célestin");
        await AssignAsync(host, there, jean, startsAt: Past);
        await AssignAsync(host, nextDoor, rose, startsAt: Past);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, AssignmentsManage);

        await AssertRefusedAsync(StartAssignmentAsync(host, marie, here, jean, "primary", replacePrimary: true));
        Assert.Equal(HttpStatusCode.Created, await StartAssignmentAsync(host, marie, here, rose, "primary", replacePrimary: true));

        // An acting assignment replaces nothing, so the other position's unit isn't asked; without replacing, the overlap is refused as before.
        Assert.Equal(HttpStatusCode.Created, await StartAssignmentAsync(host, marie, here, jean, "acting", replacePrimary: true));
        Assert.Equal(HttpStatusCode.Conflict, await StartAssignmentAsync(host, marie, here, jean, "primary", replacePrimary: false));

        // Jean still holds his position elsewhere; Rose's at the branch ended where hers began.
        Assert.Equal([there.Value], await CurrentPositionsAsync(host, jean, AssignmentKind.Primary));
        Assert.Equal([here.Value], await CurrentPositionsAsync(host, rose, AssignmentKind.Primary));
    }

    [Fact]
    public async Task AUnitAlone_DoesntCoverItsSubUnits()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: false, Structure);

        Assert.Equal(HttpStatusCode.OK, await ChangeUnitAsync(host, marie, tree.Branch, "Agence PV"));
        Assert.Equal(HttpStatusCode.Created, await CreateUnitAsync(host, marie, "PV-1", tree.Branch));
        await AssertRefusedAsync(ChangeUnitAsync(host, marie, tree.Team, "Caisse PV"));
        await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, Positions, new { unitId = tree.Team.Value, code = "NEW", title = "Nouveau" }));
    }

    [Fact]
    public async Task ARoleGivenToAPosition_GivesItsHolderTheSameUnits()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);
        var director = await PositionAsync(host, tree.Bank, "DIR-PV");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, director, marie, startsAt: Past);
        var role = await Access.RolesTests.RoleAsync(host, "Gestion de l'agence", Structure);
        await Access.RoleAssignmentsTests.GrantAsync(host, role, "position", director.Value, tree.Branch, includeSubUnits: true, validFrom: Past);

        Assert.Equal(HttpStatusCode.OK, await ChangeUnitAsync(host, new TestUser(marie), tree.Team, "Caisse PV"));
        await AssertRefusedAsync(ChangeUnitAsync(host, new TestUser(marie), tree.Sibling, "Agence du Cap"));

        // The position's own unit is the bank's: the role's scope decides, not where the position sits.
        await AssertRefusedAsync(ChangeUnitAsync(host, new TestUser(marie), tree.Bank, "Banque"));
    }

    [Fact]
    public async Task TheFlagsOfGetUnits_MatchWhatTheWritesAllow()
    {
        await using var host = await StartHostAsync();
        var tree = await TreeAsync(host);

        // An archived unit in her branch, with an archived position: the writes refuse it with 409, which isn't a refusal of the scope.
        var closed = await SubUnitAsync(host, tree.Team, "FER", "Fermé");
        var closedPosition = await PositionAsync(host, closed, "FER-1");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{closedPosition}/archive");
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{closed}/archive");
        var positions = new Dictionary<OrgUnitId, PositionId> { [closed] = closedPosition };
        foreach (var unit in tree.All)
        {
            positions[unit] = await PositionAsync(host, unit, $"P-{positions.Count}");
        }

        // Each permission on a unit with its sub-units and on a unit alone, so that both of the SQL's lists count: the structure on the branch
        // with its sub-units and on the bank alone, the assignments on the other branch alone, whose team it doesn't cover.
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);
        var bankRole = await Access.RolesTests.RoleAsync(host, "Structure de la banque", Structure);
        await Access.RoleAssignmentsTests.GrantAsync(host, bankRole, "user", marie.Id.Value, tree.Bank, validFrom: Past);
        var assignmentsRole = await Access.RolesTests.RoleAsync(host, "Affectations du Cap", AssignmentsManage);
        await Access.RoleAssignmentsTests.GrantAsync(host, assignmentsRole, "user", marie.Id.Value, tree.Sibling, validFrom: Past);
        var holder = await UserAsync(host, "Rose Célestin");
        var nobody = new TestUser(holder);

        // What each one may do, as the flags say it and as the writes answer it: a write that isn't refused with 403 is allowed,
        // whatever the rules then say (an archived unit's 409, Rose already holding a position).
        var expected = new Dictionary<OrgUnitId, (bool Structure, bool Assignments)>
        {
            [tree.Bank] = (true, false),
            [tree.Branch] = (true, false),
            [tree.Team] = (true, false),
            [closed] = (true, false),
            [tree.Sibling] = (false, true),
            [tree.SiblingTeam] = (false, false),
        };
        await CheckAsync(marie, expected, topLevel: false);
        await CheckAsync(nobody, expected.ToDictionary(pair => pair.Key, _ => (false, false)), topLevel: false);
        await CheckAsync(TestUser.Admin(), expected.ToDictionary(pair => pair.Key, _ => (true, true)), topLevel: true);

        async Task CheckAsync(TestUser user, Dictionary<OrgUnitId, (bool Structure, bool Assignments)> allowed, bool topLevel)
        {
            using var response = await host.SendAsync(HttpMethod.Get, $"{Units}?includeArchived=true", user);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var list = await ReadJsonAsync(response);
            var flags = Items(list).ToDictionary(
                unit => OrgUnitId.From(unit.GetProperty("id").GetGuid()),
                unit => (Structure: unit.GetProperty("canManageStructure").GetBoolean(), Assignments: unit.GetProperty("canManageAssignments").GetBoolean()));

            Assert.Equal(allowed.OrderBy(pair => pair.Key.Value), flags.OrderBy(pair => pair.Key.Value));
            Assert.Equal(topLevel, list.GetProperty("canManageTopLevel").GetBoolean());

            var wrong = new List<string>();
            foreach (var unit in Items(list))
            {
                var id = OrgUnitId.From(unit.GetProperty("id").GetGuid());
                var structure = await ChangeUnitAsync(host, user, id, unit.GetProperty("name").GetString()!, unit.GetProperty("code").GetString()!);
                var assignment = await StartAssignmentAsync(host, user, positions[id], holder, "acting", replacePrimary: false);
                if ((structure != HttpStatusCode.Forbidden) != flags[id].Structure || (assignment != HttpStatusCode.Forbidden) != flags[id].Assignments)
                {
                    wrong.Add($"{unit.GetProperty("code").GetString()}: flags {flags[id]}, writes {(int)structure} and {(int)assignment}");
                }
            }

            var top = await CreateUnitAsync(host, user, $"TOP-{Guid.NewGuid():N}"[..12], parent: null);
            Assert.Equal(topLevel, top != HttpStatusCode.Forbidden);
            Assert.Empty(wrong);
        }
    }

    [Fact]
    public async Task ARefusalOnAUnit_IsLoggedWithItsReason_AndNotAudited()
    {
        var logs = new LogRecorder();
        await using var host = await StartHostAsync(logs);
        var tree = await TreeAsync(host);
        var marie = await ManagerAsync(host, tree.Branch, includeSubUnits: true, Structure);
        var paths = await PathsAsync(host, tree.Sibling);

        await host.TrackAsync(async () =>
        {
            await AssertRefusedAsync(ChangeUnitAsync(host, marie, tree.Sibling, "Agence du Cap"));
            await AssertRefusedAsync(CreateUnitAsync(host, marie, "TOP-1", parent: null));
            await AssertRefusedAsync(SendAsync(host, marie, HttpMethod.Post, Positions, new { unitId = tree.Sibling.Value, code = "NEW", title = "Nouveau" }));

            // Then one she may make, whose fact the tracking waits for.
            Assert.Equal(HttpStatusCode.OK, await ChangeUnitAsync(host, marie, tree.Team, "Caisse PV"));
        });

        var refusals = logs.Entries
            .Where(entry => entry.Category == "Sgc.Shared.Infrastructure.Security.PermissionAuthorizationHandler")
            .Select(entry => (entry.Level, entry.Message))
            .ToList();
        Assert.Equal(
            [
                (LogLevel.Information, $"Request refused: the user lacks the permission {Structure} on the org unit {paths[tree.Sibling]} (OutsideScope)"),
                (LogLevel.Information, $"Request refused: the user lacks the permission {Structure} on the org unit (top level) (TenantScopeRequired)"),
                (LogLevel.Information, $"Request refused: the user lacks the permission {Structure} on the org unit {paths[tree.Sibling]} (OutsideScope)"),
            ],
            refusals);

        // Logged, not audited (ADR-0007): the refused writes published nothing; the allowed change is the only one in the log.
        var entries = await host.AuditEntriesAsync();
        Assert.Equal(tree.Team.ToString(), Assert.Single(entries, entry => entry.Action == "organization.unit.changed").SubjectId);
        Assert.DoesNotContain(entries, entry => entry.Action == "organization.position.created" || entry.SubjectId == tree.Sibling.ToString() && entry.Action != "organization.unit.created");
    }

    private async Task<ApiHost> StartHostAsync(LogRecorder? logs = null) =>
        await ApiHost.StartAsync(roles, new ApiHostOptions
        {
            ConfigureServices = services =>
            {
                AdminOrAccessResolver.Register(services);
                if (logs is not null)
                {
                    services.AddSingleton<ILoggerProvider>(logs);
                }
            },
        });

    // A bank with two branches, each with a team.
    private static async Task<Tree> TreeAsync(ApiHost host)
    {
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var team = await SubUnitAsync(host, branch, "CAI", "Caisse de Pétion-Ville");
        var sibling = await SubUnitAsync(host, bank, "CAP", "Agence du Cap-Haïtien");
        var siblingTeam = await SubUnitAsync(host, sibling, "CAP-CAI", "Caisse du Cap-Haïtien");
        return new Tree(bank, branch, team, sibling, siblingTeam);
    }

    // A user whom a role with the permissions is given directly, on the unit or at Tenant scope.
    private static async Task<TestUser> ManagerAsync(ApiHost host, OrgUnitId? unit, bool includeSubUnits, params string[] permissions)
    {
        var user = await UserAsync(host, "Marie Joseph");
        var role = await Access.RolesTests.RoleAsync(host, $"Gestion {user}", permissions);
        await Access.RoleAssignmentsTests.GrantAsync(host, role, "user", user.Value, unit, includeSubUnits, validFrom: Past);
        return new TestUser(user);
    }

    private static async Task<HttpStatusCode> SendAsync(ApiHost host, TestUser user, HttpMethod method, string path, object? body = null)
    {
        using var response = await host.SendAsync(method, path, user, body);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            Assert.Equal(PermissionMissing, (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        return response.StatusCode;
    }

    private static async Task AssertRefusedAsync(Task<HttpStatusCode> request) => Assert.Equal(HttpStatusCode.Forbidden, await request);

    private static Task<HttpStatusCode> ChangeUnitAsync(ApiHost host, TestUser user, OrgUnitId unit, string name, string? code = null) =>
        SendAsync(host, user, HttpMethod.Put, $"{Units}/{unit}", new { code = code ?? $"U{unit.Value.ToString("N")[^8..]}", name, type = "Agence" });

    private static Task<HttpStatusCode> CreateUnitAsync(ApiHost host, TestUser user, string code, OrgUnitId? parent) =>
        SendAsync(host, user, HttpMethod.Post, Units, new { code, name = $"Unité {code}", type = "Agence", parentId = parent?.Value });

    private static Task<HttpStatusCode> MoveAsync(ApiHost host, TestUser user, OrgUnitId unit, OrgUnitId? parent) =>
        SendAsync(host, user, HttpMethod.Post, $"{Units}/{unit}/move", new { parentId = parent?.Value });

    private static Task<HttpStatusCode> ChangePositionAsync(ApiHost host, TestUser user, PositionId position, OrgUnitId unit, string code) =>
        SendAsync(host, user, HttpMethod.Put, $"{Positions}/{position}", new { unitId = unit.Value, code, title = $"Poste {code}", reportsToId = (Guid?)null });

    private static Task<HttpStatusCode> StartAssignmentAsync(ApiHost host, TestUser user, PositionId position, UserId holder, string kind, bool replacePrimary) =>
        SendAsync(host, user, HttpMethod.Post, $"{Positions}/{position}/assignments", new { userId = holder.Value, kind, replacePrimary });

    private static Task<JsonElement> GetUnitAsync(ApiHost host, OrgUnitId unit) => ReadAsync(host, $"{Units}/{unit}");

    // As the administrator: under Access's resolver, a test user that the tenant doesn't have holds nothing, not even organization.read.
    private static async Task<JsonElement> ReadAsync(ApiHost host, string path)
    {
        using var response = await host.SendAsync(HttpMethod.Get, path, TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static Guid? ParentOf(JsonElement unit) =>
        unit.GetProperty("parentId").ValueKind == JsonValueKind.Null ? null : unit.GetProperty("parentId").GetGuid();

    // The positions a user holds now, of one kind.
    private static async Task<List<Guid>> CurrentPositionsAsync(ApiHost host, UserId user, AssignmentKind kind)
    {
        await using var scope = host.CreateScope(host.TenantId);
        var held = await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().FindCurrentPositionsAsync([user], Ct);
        return [.. held.GetValueOrDefault(user, []).Where(position => position.Kind == kind).Select(position => position.Position.Id.Value)];
    }

    private static async Task<Dictionary<OrgUnitId, string>> PathsAsync(ApiHost host, params OrgUnitId[] units)
    {
        await using var scope = host.CreateScope(host.TenantId);
        var found = await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().FindUnitsAsync(units, Ct);
        return units.ToDictionary(unit => unit, unit => found[unit].Path);
    }

    private sealed record Tree(OrgUnitId Bank, OrgUnitId Branch, OrgUnitId Team, OrgUnitId Sibling, OrgUnitId SiblingTeam)
    {
        public OrgUnitId[] All => [Bank, Branch, Team, Sibling, SiblingTeam];
    }
}
