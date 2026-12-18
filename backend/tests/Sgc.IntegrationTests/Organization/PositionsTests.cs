using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The positions' writes (task B3): <c>POST /api/v1/organization/positions</c>, <c>PUT /{id}</c> and <c>POST /{id}/archive</c>.
/// Only a user with <c>organization.structure.manage</c> (Tenant Admin's: <c>TestUser.Admin()</c>) makes them, in the request's tenant.
/// Unit heads are in <see cref="UnitHeadTests"/>, the audit entries in <see cref="PositionFactsTests"/>.
/// </summary>
public sealed class PositionsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Positions = "/api/v1/organization/positions";

    internal const string Units = "/api/v1/organization/units";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_Returns201WithThePosition_ReportingToAPositionOfAnotherUnit()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var head = await UnitAsync(host, "DG");
        var director = await PositionAsync(host, head, "DG-DIR");

        using var response = await host.SendAsync(
            HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = branch.Value, code = "Cai-PV", title = " Caissier ", reportsToId = director.Value });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadJsonAsync(response);
        Assert.Equal($"{Positions}/{IdOf(created)}", response.Headers.Location?.OriginalString);
        Assert.Equal((branch, "Cai-PV", "Caissier", director, "active"), Fields(created));
        var stored = Assert.Single(await StoredAsync(host), position => position.Id == IdOf(created));
        Assert.Equal((branch, "Cai-PV", "Caissier", (PositionId?)director, "active"), (stored.UnitId, stored.Code, stored.Title, stored.ReportsToId, stored.Status));
    }

    [Fact]
    public async Task Change_Returns200WithTheNewDetails_AndMovesThePositionToAnotherUnit()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var otherBranch = await UnitAsync(host, "CAP");
        var director = await PositionAsync(host, otherBranch, "DIR-CAP");
        var cashier = await PositionAsync(host, branch, "CAI-PV");

        using var response = await host.SendAsync(
            HttpMethod.Put, $"{Positions}/{cashier}", TestUser.Admin(),
            new { unitId = otherBranch.Value, code = "CAI-CAP", title = "Caissière principale", reportsToId = director.Value });
        using var cleared = await host.SendAsync(
            HttpMethod.Put, $"{Positions}/{cashier}", TestUser.Admin(), new { unitId = otherBranch.Value, code = "CAI-CAP", title = "Caissière principale", reportsToId = (Guid?)null });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((otherBranch, "CAI-CAP", "Caissière principale", director, "active"), Fields(await ReadJsonAsync(response)));
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Null(Fields(await ReadJsonAsync(cleared)).ReportsToId);
        var stored = Assert.Single(await StoredAsync(host), position => position.Id == cashier);
        Assert.Equal((otherBranch, "CAI-CAP", (PositionId?)null), (stored.UnitId, stored.Code, stored.ReportsToId));
    }

    [Fact]
    public async Task Change_ToAReportingLineThatWouldLoop_Gets409_AndChangesNothing()
    {
        // cashier → supervisor → director, across two units.
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var head = await UnitAsync(host, "DG");
        var director = await PositionAsync(host, head, "DIR");
        var supervisor = await PositionAsync(host, branch, "SUP", reportsTo: director);
        var cashier = await PositionAsync(host, branch, "CAI", reportsTo: supervisor);
        var before = await StoredAsync(host);

        foreach (var reportsTo in new[] { director, supervisor, cashier })
        {
            using var response = await host.SendAsync(
                HttpMethod.Put, $"{Positions}/{director}", TestUser.Admin(), new { unitId = head.Value, code = "DIR", title = "Poste DIR", reportsToId = reportsTo.Value });
            Assert.Equal("organization.position.reporting_cycle", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task Archive_Returns200WithTheArchivedPosition_AndItsCodeIsFreeAgain_WhateverTheCase()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI-PV");

        using var response = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/archive", TestUser.Admin());
        using var reused = await host.SendAsync(HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = branch.Value, code = "cai-pv", title = "Caissier" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((branch, "CAI-PV", "Poste CAI-PV", null, "archived"), Fields(await ReadJsonAsync(response)));
        Assert.Equal(HttpStatusCode.Created, reused.StatusCode);
        Assert.Equal([("active", "cai-pv"), ("archived", "CAI-PV")], (await StoredAsync(host)).Select(position => (position.Status, position.Code)).Order());
    }

    [Fact]
    public async Task Archive_WhileAnActivePositionReportsToIt_Gets409_ButAnArchivedOneDoesntBlockIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        var cashier = await PositionAsync(host, branch, "CAI", reportsTo: director);

        using var blocked = await host.SendAsync(HttpMethod.Post, $"{Positions}/{director}/archive", TestUser.Admin());
        Assert.Equal("organization.position.has_reports", (await ReadProblemAsync(blocked, 409)).GetProperty("code").GetString());

        using var report = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/archive", TestUser.Admin());
        using var archived = await host.SendAsync(HttpMethod.Post, $"{Positions}/{director}/archive", TestUser.Admin());

        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        Assert.All(await StoredAsync(host), position => Assert.Equal("archived", position.Status));
    }

    [Fact]
    public async Task AnArchivedPosition_RefusesEveryWrite_AndNoPositionCanReportToIt_With409()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var old = await PositionAsync(host, branch, "OLD");
        var cashier = await PositionAsync(host, branch, "CAI");
        using (var archive = await host.SendAsync(HttpMethod.Post, $"{Positions}/{old}/archive", TestUser.Admin()))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        var before = await StoredAsync(host);

        using var change = await host.SendAsync(HttpMethod.Put, $"{Positions}/{old}", TestUser.Admin(), new { unitId = branch.Value, code = "OLD2", title = "Ancien", reportsToId = (Guid?)null });
        using var archiveAgain = await host.SendAsync(HttpMethod.Post, $"{Positions}/{old}/archive", TestUser.Admin());
        using var createReporting = await host.SendAsync(
            HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = branch.Value, code = "NEW", title = "Nouveau", reportsToId = old.Value });
        using var changeReporting = await host.SendAsync(
            HttpMethod.Put, $"{Positions}/{cashier}", TestUser.Admin(), new { unitId = branch.Value, code = "CAI", title = "Poste CAI", reportsToId = old.Value });

        Assert.Equal("organization.position.archived", (await ReadProblemAsync(change, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.archived", (await ReadProblemAsync(archiveAgain, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.reports_to_archived", (await ReadProblemAsync(createReporting, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.reports_to_archived", (await ReadProblemAsync(changeReporting, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task AnArchivedUnit_TakesNoPosition_ByCreateOrByMove_With409()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var old = await UnitAsync(host, "OLD");
        var cashier = await PositionAsync(host, branch, "CAI");
        using (var archive = await host.SendAsync(HttpMethod.Post, $"{Units}/{old}/archive", TestUser.Admin()))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        using var create = await host.SendAsync(HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = old.Value, code = "NEW", title = "Nouveau" });
        using var move = await host.SendAsync(HttpMethod.Put, $"{Positions}/{cashier}", TestUser.Admin(), new { unitId = old.Value, code = "CAI", title = "Poste CAI", reportsToId = (Guid?)null });

        Assert.Equal("organization.position.unit_archived", (await ReadProblemAsync(create, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.unit_archived", (await ReadProblemAsync(move, 409)).GetProperty("code").GetString());
        Assert.Equal(branch, Assert.Single(await StoredAsync(host)).UnitId);
    }

    [Fact]
    public async Task ArchivingAUnit_WithAnActivePosition_Gets409_UntilThePositionIsArchived()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");

        using var blocked = await host.SendAsync(HttpMethod.Post, $"{Units}/{branch}/archive", TestUser.Admin());
        Assert.Equal("organization.unit.has_positions", (await ReadProblemAsync(blocked, 409)).GetProperty("code").GetString());

        using var position = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/archive", TestUser.Admin());
        using var unit = await host.SendAsync(HttpMethod.Post, $"{Units}/{branch}/archive", TestUser.Admin());

        Assert.Equal(HttpStatusCode.OK, position.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unit.StatusCode);
    }

    [Fact]
    public async Task ACodeAnotherActivePositionHas_WhateverTheCase_Gets409_OnCreateAndOnChange_ButAUnitsCodeDoesnt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");

        using var create = await host.SendAsync(HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = branch.Value, code = "cai", title = "Doublon" });
        using var change = await host.SendAsync(HttpMethod.Put, $"{Positions}/{teller}", TestUser.Admin(), new { unitId = branch.Value, code = "Cai", title = "Guichetier", reportsToId = (Guid?)null });
        using var ownCase = await host.SendAsync(HttpMethod.Put, $"{Positions}/{cashier}", TestUser.Admin(), new { unitId = branch.Value, code = "Cai", title = "Caissier", reportsToId = (Guid?)null });
        using var unitsCode = await host.SendAsync(HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = branch.Value, code = "PV", title = "Poste PV", reportsToId = (Guid?)null });

        Assert.Equal("organization.position.code_taken", (await ReadProblemAsync(create, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.code_taken", (await ReadProblemAsync(change, 409)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, ownCase.StatusCode);
        Assert.Equal(HttpStatusCode.Created, unitsCode.StatusCode);
    }

    [Fact]
    public async Task WithoutThePermission_EachWriteGets403WithItsCode_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var before = await StoredAsync(host);

        foreach (var (method, path, body) in Writes(branch, cashier))
        {
            using var response = await host.SendAsync(method, path, TestUser.Reader(), body);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task WithoutASession_EachWriteGets401_AndWithoutTheCsrfHeader_403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");

        foreach (var (method, path, body) in Writes(branch, cashier))
        {
            using var anonymous = await host.SendAsync(method, path, user: null, body);
            using var withoutCsrf = await host.SendAsync(method, path, TestUser.Admin(), body, csrf: false);
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
            Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task AnotherTenantsPositionOrUnit_IsNotFound_AndStaysAsItWas()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var demoUnit = await UnitAsync(demo, "PV");
        var demoPosition = await PositionAsync(demo, demoUnit, "CAI");
        var acmeUnit = await UnitAsync(acme, "PV");
        var acmePosition = await PositionAsync(acme, acmeUnit, "CAI");
        var before = await StoredAsync(demo);

        using var change = await acme.SendAsync(HttpMethod.Put, $"{Positions}/{demoPosition}", TestUser.Admin(), new { unitId = acmeUnit.Value, code = "X", title = "X", reportsToId = (Guid?)null });
        using var archive = await acme.SendAsync(HttpMethod.Post, $"{Positions}/{demoPosition}/archive", TestUser.Admin());
        using var createIn = await acme.SendAsync(HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = demoUnit.Value, code = "X", title = "X" });
        using var moveTo = await acme.SendAsync(HttpMethod.Put, $"{Positions}/{acmePosition}", TestUser.Admin(), new { unitId = demoUnit.Value, code = "CAI", title = "X", reportsToId = (Guid?)null });
        using var reportTo = await acme.SendAsync(
            HttpMethod.Put, $"{Positions}/{acmePosition}", TestUser.Admin(), new { unitId = acmeUnit.Value, code = "CAI", title = "X", reportsToId = demoPosition.Value });

        Assert.Equal("organization.position.not_found", (await ReadProblemAsync(change, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.position.not_found", (await ReadProblemAsync(archive, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(createIn, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(moveTo, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.position.reports_to_not_found", (await ReadProblemAsync(reportTo, 404)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(demo));

        // Codes are unique per tenant: both have a CAI.
        Assert.Equal(2, before.Count(position => position.Code == "CAI"));
    }

    [Fact]
    public async Task AnInvalidRequest_Gets400_WithAFieldCodeEach_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var before = await StoredAsync(host);

        using var missing = await host.SendAsync(HttpMethod.Post, Positions, TestUser.Admin(), new { });
        using var invalid = await host.SendAsync(HttpMethod.Put, $"{Positions}/{cashier}", TestUser.Admin(), new { unitId = branch.Value, code = "CAI\n", title = new string('t', 151) });
        using var badId = await host.SendAsync(HttpMethod.Post, $"{Positions}/not-an-id/archive", TestUser.Admin());
        using var badReportsTo = await host.SendAsync(
            HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = branch.Value, code = "X", title = "X", reportsToId = "00000000-0000-0000-0000-000000000000" });

        Assert.Equal(
            [("code", "validation.required"), ("title", "validation.required"), ("unitId", "validation.required")],
            FieldCodes(await ReadProblemAsync(missing, 400)));
        Assert.Equal(
            [("code", "validation.format"), ("reportsToId", "validation.required"), ("title", "validation.length")],
            FieldCodes(await ReadProblemAsync(invalid, 400)));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badReportsTo, 400)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task TwoReportingChangesAtOnceThatWouldLoop_OneGets409_AndNoLineLoops()
    {
        // Each change is fine alone; together A would report to B and B to A. The structure lock serializes them, so the second sees the first.
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");

        for (var round = 0; round < 5; round++)
        {
            var a = await PositionAsync(host, branch, $"A{round}");
            var b = await PositionAsync(host, branch, $"B{round}");

            var changes = await Task.WhenAll(
                host.SendAsync(HttpMethod.Put, $"{Positions}/{a}", TestUser.Admin(), new { unitId = branch.Value, code = $"A{round}", title = $"Poste A{round}", reportsToId = b.Value }),
                host.SendAsync(HttpMethod.Put, $"{Positions}/{b}", TestUser.Admin(), new { unitId = branch.Value, code = $"B{round}", title = $"Poste B{round}", reportsToId = a.Value }));

            try
            {
                Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], changes.Select(change => change.StatusCode).Order());
                var refused = Assert.Single(changes, change => change.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal("organization.position.reporting_cycle", (await ReadJsonAsync(refused)).GetProperty("code").GetString());
            }
            finally
            {
                foreach (var change in changes)
                {
                    change.Dispose();
                }
            }
        }

        // No reporting line comes back to where it started.
        var reportsTo = (await StoredAsync(host)).ToDictionary(position => position.Id, position => position.ReportsToId);
        Assert.All(reportsTo.Keys, start =>
        {
            var seen = new HashSet<PositionId>();
            for (PositionId? current = start; current is { } id; current = reportsTo[id])
            {
                Assert.True(seen.Add(id), $"The reporting line from {start} loops.");
            }
        });
    }

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Writes(OrgUnitId unit, PositionId position) =>
    [
        (HttpMethod.Post, Positions, new { unitId = unit.Value, code = "NEW", title = "Nouveau" }),
        (HttpMethod.Put, $"{Positions}/{position}", new { unitId = unit.Value, code = "CAI2", title = "Caissier", reportsToId = (Guid?)null }),
        (HttpMethod.Post, $"{Positions}/{position}/archive", null),
    ];

    internal static async Task<OrgUnitId> UnitAsync(ApiHost host, string code)
    {
        using var response = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { code, name = $"Unité {code}", type = "Agence" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return OrgUnitId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
    }

    internal static async Task<PositionId> PositionAsync(ApiHost host, OrgUnitId unit, string code, PositionId? reportsTo = null)
    {
        using var response = await host.SendAsync(
            HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = unit.Value, code, title = $"Poste {code}", reportsToId = reportsTo?.Value });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return IdOf(await ReadJsonAsync(response));
    }

    private static PositionId IdOf(JsonElement position) => PositionId.From(position.GetProperty("id").GetGuid());

    private static (OrgUnitId UnitId, string? Code, string? Title, PositionId? ReportsToId, string? Status) Fields(JsonElement position) =>
    (
        OrgUnitId.From(position.GetProperty("unitId").GetGuid()),
        position.GetProperty("code").GetString(),
        position.GetProperty("title").GetString(),
        position.GetProperty("reportsToId").ValueKind == JsonValueKind.Null ? null : PositionId.From(position.GetProperty("reportsToId").GetGuid()),
        position.GetProperty("status").GetString()
    );

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    // Every tenant's positions, read past row-level security, in a stable order.
    private static async Task<List<StoredPosition>> StoredAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT id, unit_id, reports_to_id, code, title, status, tenant_id FROM organization.positions ORDER BY id",
            reader => new StoredPosition(
                PositionId.From(reader.GetGuid(0)),
                OrgUnitId.From(reader.GetGuid(1)),
                reader.IsDBNull(2) ? null : PositionId.From(reader.GetGuid(2)),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5).ToLowerInvariant(),
                reader.GetGuid(6)),
            Ct);

    private sealed record StoredPosition(PositionId Id, OrgUnitId UnitId, PositionId? ReportsToId, string Code, string Title, string Status, Guid TenantId);
}
