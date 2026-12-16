using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The org chart's reads of units (task B5): <c>GET /api/v1/organization/units</c>, the whole tree, and <c>GET /units/{id}</c>, a unit with its positions
/// and their current holders. Every signed-in user reads them (<c>organization.read</c>), in the request's tenant only.
/// </summary>
public sealed class OrgUnitReadsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Past = "2025-01-06T08:00:00-05:00";

    internal const string Future = "2030-01-01T00:00:00Z";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListUnits_IsTheWholeTree_ByName_WithDepthHeadAndCountsOfActiveAndVacantPositions()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var team = await SubUnitAsync(host, branch, "CRE", "Crédit");
        var closed = await UnitAsync(host, "OLD");
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{closed}/archive");
        var director = await PositionAsync(host, branch, "DIR");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var former = await PositionAsync(host, branch, "ANC");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{former}/archive");
        await SendOkAsync(host, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
        await AssignAsync(host, director, await UserAsync(host, "Marie Joseph"));
        await AssignAsync(host, cashier, await UserAsync(host, "Jean Pierre"), startsAt: Future);
        await AssignAsync(host, teller, await UserAsync(host, "Rose Michel"), startsAt: Past, endsAt: "2025-06-30T00:00:00Z");

        var tree = await GetOkAsync(host, Units);

        // Only the director's seat is held now: the cashier's holder starts later and the teller's left.
        Assert.Equal(
            [
                (branch.Value, (Guid?)bank.Value, "PV", "Agence de Pétion-Ville", "active", 1, (Guid?)director.Value, 3, 2),
                (team.Value, branch.Value, "CRE", "Crédit", "active", 2, null, 0, 0),
                (bank.Value, null, "BNK", "Unité BNK", "active", 0, null, 0, 0),
            ],
            Items(tree).Select(TreeFields));
        var head = Items(tree)[0].GetProperty("head");
        Assert.Equal(("DIR", "Poste DIR"), (head.GetProperty("code").GetString(), head.GetProperty("title").GetString()));

        var withArchived = Items(await GetOkAsync(host, $"{Units}?includeArchived=true"));
        Assert.Equal(["Agence de Pétion-Ville", "Crédit", "Unité BNK", "Unité OLD"], withArchived.Select(unit => unit.GetProperty("name").GetString()));
        Assert.Equal("archived", withArchived[3].GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetUnit_IsTheUnit_WithItsPositionsByTitle_AndTheirCurrentHoldersByStart()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var director = await PositionAsync(host, branch, "DIR");
        var cashier = await PositionAsync(host, branch, "CAI", reportsTo: director);
        var former = await PositionAsync(host, branch, "ANC");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{former}/archive");
        await SendOkAsync(host, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
        var marie = await UserAsync(host, "Marie Joseph");
        var paul = await UserAsync(host, "Paul Étienne");
        var marieAssignment = await AssignAsync(host, director, marie);
        var paulAssignment = await AssignAsync(host, director, paul, kind: "acting");
        await AssignAsync(host, cashier, await UserAsync(host, "Jean Pierre"), startsAt: Future);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{paul}'", Ct);

        var unit = await GetOkAsync(host, $"{Units}/{branch}");

        Assert.Equal(
            (branch.Value, bank.Value, "PV", "Agence de Pétion-Ville", "Agence", "active", 1, director.Value),
            (unit.GetProperty("id").GetGuid(), unit.GetProperty("parentId").GetGuid(), unit.GetProperty("code").GetString(),
             unit.GetProperty("name").GetString(), unit.GetProperty("type").GetString(), unit.GetProperty("status").GetString(),
             unit.GetProperty("depth").GetInt32(), unit.GetProperty("head").GetProperty("id").GetGuid()));
        var positions = unit.GetProperty("positions").EnumerateArray().ToList();
        Assert.Equal([("CAI", "active", "DIR"), ("DIR", "active", null)], positions.Select(position => (
            position.GetProperty("code").GetString(),
            position.GetProperty("status").GetString(),
            position.GetProperty("reportsTo").ValueKind == JsonValueKind.Null ? null : position.GetProperty("reportsTo").GetProperty("code").GetString())));
        Assert.Empty(positions[0].GetProperty("holders").EnumerateArray());
        Assert.Equal(
            [
                (marieAssignment.Value, marie.Value, "Marie Joseph", false, "primary"),
                (paulAssignment.Value, paul.Value, "Paul Étienne", true, "acting"),
            ],
            positions[1].GetProperty("holders").EnumerateArray().Select(HolderFields));

        var withArchived = await GetOkAsync(host, $"{Units}/{branch}?includeArchived=true");
        Assert.Equal(["ANC", "CAI", "DIR"], withArchived.GetProperty("positions").EnumerateArray().Select(position => position.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task AnotherTenantsUnits_NeverAppear_AndOneOfThem_IsNotFound()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var demoUnit = await UnitAsync(demo, "PV");
        var acmeUnit = await UnitAsync(acme, "CAP");
        await PositionAsync(acme, acmeUnit, "CAI");

        var demoTree = Items(await GetOkAsync(demo, Units));
        using var other = await demo.SendAsync(HttpMethod.Get, $"{Units}/{acmeUnit}", TestUser.Reader());

        Assert.Equal([demoUnit.Value], demoTree.Select(unit => unit.GetProperty("id").GetGuid()));
        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(other, 404)).GetProperty("code").GetString());
        Assert.Equal([acmeUnit.Value], Items(await GetOkAsync(acme, Units)).Select(unit => unit.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task WithoutASession_Is401()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var unit = await UnitAsync(host, "PV");

        using var list = await host.SendAsync(HttpMethod.Get, Units, user: null);
        using var one = await host.SendAsync(HttpMethod.Get, $"{Units}/{unit}", user: null);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (list.StatusCode, one.StatusCode));
    }

    [Fact]
    public async Task AnInvalidRequest_Is400()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var flag = await host.SendAsync(HttpMethod.Get, $"{Units}?includeArchived=maybe", TestUser.Reader());
        using var id = await host.SendAsync(HttpMethod.Get, $"{Units}/not-an-id", TestUser.Reader());

        Assert.Equal("http.bad_request", (await ReadProblemAsync(flag, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(id, 400)).GetProperty("code").GetString());
    }

    internal static async Task<OrgUnitId> SubUnitAsync(ApiHost host, OrgUnitId parent, string code, string name)
    {
        using var response = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { code, name, type = "Agence", parentId = parent.Value });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return OrgUnitId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
    }

    internal static async Task SendOkAsync(ApiHost host, HttpMethod method, string path, object? body = null)
    {
        using var response = await host.SendAsync(method, path, TestUser.Admin(), body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A read, as a user without SGC's role, who holds only the EveryUser permissions: <c>organization.read</c> is one.</summary>
    internal static async Task<JsonElement> GetOkAsync(ApiHost host, string path)
    {
        using var response = await host.SendAsync(HttpMethod.Get, path, TestUser.Reader());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    internal static List<JsonElement> Items(JsonElement list) => [.. list.GetProperty("items").EnumerateArray()];

    internal static (Guid AssignmentId, Guid UserId, string? Name, bool IsDeactivated, string? Kind) HolderFields(JsonElement holder) =>
    (
        holder.GetProperty("assignmentId").GetGuid(),
        holder.GetProperty("user").GetProperty("id").GetGuid(),
        holder.GetProperty("user").GetProperty("displayName").GetString(),
        holder.GetProperty("user").GetProperty("isDeactivated").GetBoolean(),
        holder.GetProperty("kind").GetString()
    );

    private static (Guid Id, Guid? ParentId, string? Code, string? Name, string? Status, int Depth, Guid? Head, int Positions, int Vacant) TreeFields(JsonElement unit) =>
    (
        unit.GetProperty("id").GetGuid(),
        unit.GetProperty("parentId").ValueKind == JsonValueKind.Null ? null : unit.GetProperty("parentId").GetGuid(),
        unit.GetProperty("code").GetString(),
        unit.GetProperty("name").GetString(),
        unit.GetProperty("status").GetString(),
        unit.GetProperty("depth").GetInt32(),
        unit.GetProperty("head").ValueKind == JsonValueKind.Null ? null : unit.GetProperty("head").GetProperty("id").GetGuid(),
        unit.GetProperty("positionCount").GetInt32(),
        unit.GetProperty("vacantPositionCount").GetInt32()
    );
}
