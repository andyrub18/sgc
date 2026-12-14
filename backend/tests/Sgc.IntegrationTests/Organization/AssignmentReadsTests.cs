using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The org chart's reads of assignments (task B5): <c>GET /api/v1/organization/assignments?userId=</c>, a user's assignments a page at a time,
/// and <c>GET /assignments/{id}</c>, the <c>Location</c> of a new assignment. Every signed-in user reads them (<c>organization.read</c>),
/// in the request's tenant only.
/// </summary>
public sealed class AssignmentReadsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListAssignments_IsTheUsersAssignments_LatestStartFirst_WithTheirState_AndNoWithdrawnOne()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var analyst = await PositionAsync(host, branch, "ANA");
        var cashier = await PositionAsync(host, branch, "CAI");
        var director = await PositionAsync(host, branch, "DIR");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        var past = await AssignAsync(host, analyst, marie, startsAt: "2024-01-01T00:00:00Z", endsAt: "2025-01-01T00:00:00Z");
        var current = await AssignAsync(host, cashier, marie, startsAt: Past);
        var future = await AssignAsync(host, director, marie, kind: "acting", startsAt: Future);
        var withdrawn = await AssignAsync(host, teller, marie, kind: "acting", startsAt: "2032-01-01T00:00:00Z");
        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{withdrawn}/end");
        await AssignAsync(host, cashier, await UserAsync(host, "Jean Pierre"));

        var page = await GetOkAsync(host, $"{Assignments}?userId={marie}");

        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
        Assert.Equal(
            [
                (future.Value, "DIR", "PV", "acting", "2030-01-01T00:00:00+00:00", (string?)null, "future"),
                (current.Value, "CAI", "PV", "primary", "2025-01-06T13:00:00+00:00", null, "current"),
                (past.Value, "ANA", "PV", "primary", "2024-01-01T00:00:00+00:00", "2025-01-01T00:00:00+00:00", "past"),
            ],
            Items(page).Select(assignment => (
                assignment.GetProperty("id").GetGuid(),
                assignment.GetProperty("position").GetProperty("code").GetString(),
                assignment.GetProperty("unit").GetProperty("code").GetString(),
                assignment.GetProperty("kind").GetString(),
                assignment.GetProperty("startsAt").GetString(),
                assignment.GetProperty("endsAt").GetString(),
                assignment.GetProperty("state").GetString())));
    }

    [Fact]
    public async Task ListAssignments_PagesByStartThenId_AndACursorStaysRight_WhenAssignmentsAreAddedBetweenTwoPages()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var marie = await UserAsync(host, "Marie Joseph");
        var first = await AssignAsync(host, await PositionAsync(host, branch, "A"), marie, kind: "acting", startsAt: "2026-01-01T00:00:00Z");
        var second = await AssignAsync(host, await PositionAsync(host, branch, "B"), marie, kind: "acting", startsAt: "2025-01-01T00:00:00Z");
        var third = await AssignAsync(host, await PositionAsync(host, branch, "C"), marie, kind: "acting", startsAt: "2024-01-01T00:00:00Z");

        var page1 = await GetOkAsync(host, $"{Assignments}?userId={marie}&pageSize=2");
        Assert.Equal([first.Value, second.Value], Ids(page1));

        // One that starts later than the cursor, which the next page never shows, and one that starts earlier, which it does.
        await AssignAsync(host, await PositionAsync(host, branch, "D"), marie, kind: "acting", startsAt: "2027-01-01T00:00:00Z");
        var earlier = await AssignAsync(host, await PositionAsync(host, branch, "E"), marie, kind: "acting", startsAt: "2020-01-01T00:00:00Z");

        var page2 = await GetOkAsync(host, $"{Assignments}?userId={marie}&pageSize=2&cursor={Uri.EscapeDataString(page1.GetProperty("nextCursor").GetString()!)}");

        Assert.Equal([third.Value, earlier.Value], Ids(page2));
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task GetAssignment_IsTheAssignment_WithItsPositionUnitHolderAndState_WithdrawnOnesToo_AtTheLocationOfANewOne()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var cashier = await PositionAsync(host, branch, "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        using var created = await host.SendAsync(
            HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = marie.Value, kind = "acting", startsAt = Future });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var location = created.Headers.Location!.OriginalString;

        var assignment = await GetOkAsync(host, location);

        Assert.Equal(
            ((await ReadJsonAsync(created)).GetProperty("id").GetGuid(), cashier.Value, "Poste CAI", branch.Value, "Agence de Pétion-Ville", marie.Value,
             "Marie Joseph", false, "acting", "2030-01-01T00:00:00+00:00", JsonValueKind.Null, "future"),
            (assignment.GetProperty("id").GetGuid(), assignment.GetProperty("position").GetProperty("id").GetGuid(),
             assignment.GetProperty("position").GetProperty("title").GetString(), assignment.GetProperty("unit").GetProperty("id").GetGuid(),
             assignment.GetProperty("unit").GetProperty("name").GetString(), assignment.GetProperty("user").GetProperty("id").GetGuid(),
             assignment.GetProperty("user").GetProperty("displayName").GetString(), assignment.GetProperty("user").GetProperty("isDeactivated").GetBoolean(),
             assignment.GetProperty("kind").GetString(), assignment.GetProperty("startsAt").GetString(), assignment.GetProperty("endsAt").ValueKind,
             assignment.GetProperty("state").GetString()));

        await SendOkAsync(host, HttpMethod.Post, $"{location}/end");
        var withdrawn = await GetOkAsync(host, location);
        Assert.Equal(("withdrawn", "2030-01-01T00:00:00+00:00"), (withdrawn.GetProperty("state").GetString(), withdrawn.GetProperty("endsAt").GetString()));
    }

    [Fact]
    public async Task AnotherTenantsAssignments_NeverAppear_AndOneOfThem_IsNotFound()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var acmeUser = await UserAsync(acme, "Marie Joseph");
        var acmeAssignment = await AssignAsync(acme, await PositionAsync(acme, await UnitAsync(acme, "CAP"), "CAI"), acmeUser);

        var list = await GetOkAsync(demo, $"{Assignments}?userId={acmeUser}");
        using var other = await demo.SendAsync(HttpMethod.Get, $"{Assignments}/{acmeAssignment}", TestUser.Reader());

        Assert.Empty(Items(list));
        Assert.Equal("organization.assignment.not_found", (await ReadProblemAsync(other, 404)).GetProperty("code").GetString());
        Assert.Equal([acmeAssignment.Value], Ids(await GetOkAsync(acme, $"{Assignments}?userId={acmeUser}")));
    }

    [Fact]
    public async Task WithoutASession_Is401()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, await PositionAsync(host, await UnitAsync(host, "PV"), "CAI"), marie);

        using var list = await host.SendAsync(HttpMethod.Get, $"{Assignments}?userId={marie}", user: null);
        using var one = await host.SendAsync(HttpMethod.Get, $"{Assignments}/{assignment}", user: null);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (list.StatusCode, one.StatusCode));
    }

    [Fact]
    public async Task AnInvalidRequest_Is400()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var user = Guid.CreateVersion7();

        using var noUser = await host.SendAsync(HttpMethod.Get, Assignments, TestUser.Reader());
        using var badUser = await host.SendAsync(HttpMethod.Get, $"{Assignments}?userId=not-an-id", TestUser.Reader());
        using var badId = await host.SendAsync(HttpMethod.Get, $"{Assignments}/not-an-id", TestUser.Reader());
        using var badPage = await host.SendAsync(HttpMethod.Get, $"{Assignments}?userId={user}&pageSize=0&cursor=bm9wZQ", TestUser.Reader());

        Assert.Equal("http.bad_request", (await ReadProblemAsync(badUser, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Equal([("userId", "validation.required")], await FieldCodesAsync(noUser));
        Assert.Equal([("cursor", "validation.format"), ("pageSize", "validation.range")], await FieldCodesAsync(badPage));
    }

    private static async Task<List<(string Field, string? Code)>> FieldCodesAsync(HttpResponseMessage response)
    {
        var problem = await ReadProblemAsync(response, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    private static List<Guid> Ids(JsonElement page) => [.. Items(page).Select(assignment => assignment.GetProperty("id").GetGuid())];
}
