using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// A unit's head (task B3): <c>PUT /api/v1/organization/units/{id}/head</c> makes one of the unit's own active positions its head, or clears it.
/// Archiving the head position, or moving it to another unit, clears the head in the same transaction (owner's decision, 2026-12-14).
/// </summary>
public sealed class UnitHeadTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SetHead_Returns200WithTheUnit_AndTheHeadCanBeReplacedThenCleared()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        var deputy = await PositionAsync(host, branch, "ADJ");

        using var set = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { positionId = director.Value });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        var unit = await ReadJsonAsync(set);
        Assert.Equal(branch.Value, unit.GetProperty("id").GetGuid());
        Assert.Equal(director, HeadOf(unit));
        Assert.Equal(director, await StoredHeadAsync(host, branch));

        using var replaced = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { positionId = deputy.Value });
        Assert.Equal(deputy, HeadOf(await ReadJsonAsync(replaced)));
        Assert.Equal(deputy, await StoredHeadAsync(host, branch));

        using var cleared = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { positionId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Null(HeadOf(await ReadJsonAsync(cleared)));
        Assert.Null(await StoredHeadAsync(host, branch));
    }

    [Fact]
    public async Task APositionOfAnotherUnit_AnArchivedPosition_OrAnArchivedUnit_Gets409_AndTheHeadStays()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var otherBranch = await UnitAsync(host, "CAP");
        var old = await UnitAsync(host, "OLD");
        var director = await PositionAsync(host, branch, "DIR");
        var archived = await PositionAsync(host, branch, "ARC");
        var elsewhere = await PositionAsync(host, otherBranch, "DIR-CAP");
        await SucceedsAsync(host, HttpMethod.Put, Head(branch), new { positionId = director.Value });
        await SucceedsAsync(host, HttpMethod.Post, $"{Positions}/{archived}/archive", null);
        await SucceedsAsync(host, HttpMethod.Post, $"{Units}/{old}/archive", null);

        using var outside = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { positionId = elsewhere.Value });
        using var archivedHead = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { positionId = archived.Value });
        using var archivedUnit = await host.SendAsync(HttpMethod.Put, Head(old), TestUser.Admin(), new { positionId = (Guid?)null });

        Assert.Equal("organization.unit.head_outside_unit", (await ReadProblemAsync(outside, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.archived", (await ReadProblemAsync(archivedHead, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.archived", (await ReadProblemAsync(archivedUnit, 409)).GetProperty("code").GetString());
        Assert.Equal(director, await StoredHeadAsync(host, branch));
    }

    [Fact]
    public async Task ArchivingTheHeadPosition_ClearsTheHead()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        await SucceedsAsync(host, HttpMethod.Put, Head(branch), new { positionId = director.Value });

        await SucceedsAsync(host, HttpMethod.Post, $"{Positions}/{director}/archive", null);

        Assert.Null(await StoredHeadAsync(host, branch));
    }

    [Fact]
    public async Task MovingTheHeadPositionToAnotherUnit_ClearsTheOldUnitsHead_AndLeavesTheNewUnitsHead()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var otherBranch = await UnitAsync(host, "CAP");
        var director = await PositionAsync(host, branch, "DIR");
        var otherDirector = await PositionAsync(host, otherBranch, "DIR-CAP");
        await SucceedsAsync(host, HttpMethod.Put, Head(branch), new { positionId = director.Value });
        await SucceedsAsync(host, HttpMethod.Put, Head(otherBranch), new { positionId = otherDirector.Value });

        // A change that keeps the unit keeps the head.
        await SucceedsAsync(host, HttpMethod.Put, $"{Positions}/{director}", new { unitId = branch.Value, code = "DIR", title = "Directeur d'agence", reportsToId = (Guid?)null });
        Assert.Equal(director, await StoredHeadAsync(host, branch));

        await SucceedsAsync(host, HttpMethod.Put, $"{Positions}/{director}", new { unitId = otherBranch.Value, code = "DIR", title = "Directeur d'agence", reportsToId = (Guid?)null });

        Assert.Null(await StoredHeadAsync(host, branch));
        Assert.Equal(otherDirector, await StoredHeadAsync(host, otherBranch));
    }

    [Fact]
    public async Task AnotherTenantsUnitOrPosition_OrAnUnknownOne_IsNotFound()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var demoUnit = await UnitAsync(demo, "PV");
        var demoPosition = await PositionAsync(demo, demoUnit, "DIR");
        var acmeUnit = await UnitAsync(acme, "PV");

        using var unit = await acme.SendAsync(HttpMethod.Put, Head(demoUnit), TestUser.Admin(), new { positionId = (Guid?)null });
        using var position = await acme.SendAsync(HttpMethod.Put, Head(acmeUnit), TestUser.Admin(), new { positionId = demoPosition.Value });
        using var unknown = await acme.SendAsync(HttpMethod.Put, Head(acmeUnit), TestUser.Admin(), new { positionId = PositionId.New().Value });

        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(unit, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.position.not_found", (await ReadProblemAsync(position, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.position.not_found", (await ReadProblemAsync(unknown, 404)).GetProperty("code").GetString());
        Assert.Null(await StoredHeadAsync(demo, demoUnit));
    }

    [Fact]
    public async Task WithoutThePermission403_WithoutASession401_WithoutTheCsrfHeader403_AndABadId400()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        var body = new { positionId = director.Value };

        using var reader = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Reader(), body);
        using var anonymous = await host.SendAsync(HttpMethod.Put, Head(branch), user: null, body);
        using var withoutCsrf = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), body, csrf: false);
        using var badId = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { positionId = "not-an-id" });

        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(reader, 403)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
        Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Null(await StoredHeadAsync(host, branch));
    }

    // A null position clears the head, so a body that leaves the position out is refused rather than read as null.
    [Fact]
    public async Task ABodyThatLeavesThePositionOut_Gets400_AndTheHeadStays()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        await SucceedsAsync(host, HttpMethod.Put, Head(branch), new { positionId = director.Value });

        using var missing = await host.SendAsync(HttpMethod.Put, Head(branch), TestUser.Admin(), new { });

        var problem = await ReadProblemAsync(missing, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        Assert.Equal("validation.required", Assert.Single(problem.GetProperty("errors").GetProperty("positionId").EnumerateArray()).GetString());
        Assert.Equal(director, await StoredHeadAsync(host, branch));
    }

    private static string Head(OrgUnitId unit) => $"{Units}/{unit}/head";

    private static PositionId? HeadOf(JsonElement unit) =>
        unit.GetProperty("headPositionId").ValueKind == JsonValueKind.Null ? null : PositionId.From(unit.GetProperty("headPositionId").GetGuid());

    private static async Task SucceedsAsync(ApiHost host, HttpMethod method, string path, object? body)
    {
        using var response = await host.SendAsync(method, path, TestUser.Admin(), body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
    }

    // The unit's stored head, read past row-level security.
    private static async Task<PositionId?> StoredHeadAsync(ApiHost host, OrgUnitId unit) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT head_position_id FROM organization.org_units WHERE id = '{unit}'",
            reader => reader.IsDBNull(0) ? (PositionId?)null : PositionId.From(reader.GetGuid(0)),
            Ct));
}
