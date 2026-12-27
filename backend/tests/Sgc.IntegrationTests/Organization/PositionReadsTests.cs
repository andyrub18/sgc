using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The org chart's reads of positions (task B5): <c>GET /api/v1/organization/positions</c>, a page at a time, filtered in SQL, and
/// <c>GET /positions/{id}</c>, a position with its holders. Every signed-in user reads them (<c>organization.read</c>), in the request's tenant only.
/// </summary>
public sealed class PositionReadsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListPositions_IsByTitle_EachWithItsUnitHeadMarkReportingLineAndCurrentHolders()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var director = await TitledPositionAsync(host, branch, "DIR-PV", "Directeur d'agence");
        var cashier = await TitledPositionAsync(host, branch, "CAI-PV", "Caissier", reportsTo: director);
        await SendOkAsync(host, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
        var marie = await UserAsync(host, "Marie Joseph");
        var jean = await UserAsync(host, "Jean Pierre");
        var marieAssignment = await AssignAsync(host, cashier, marie, startsAt: Past);
        var jeanAssignment = await AssignAsync(host, cashier, jean);
        await AssignAsync(host, director, await UserAsync(host, "Rose Michel"), startsAt: Future);

        var page = await GetOkAsync(host, Positions);

        var items = Items(page);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
        Assert.Equal(
            [
                (cashier.Value, "CAI-PV", "Caissier", branch.Value, "PV", "Agence de Pétion-Ville", false, (Guid?)director.Value, "active"),
                (director.Value, "DIR-PV", "Directeur d'agence", branch.Value, "PV", "Agence de Pétion-Ville", true, null, "active"),
            ],
            items.Select(PositionFields));
        Assert.Equal(
            [(marieAssignment.Value, marie.Value, "Marie Joseph", false, "primary"), (jeanAssignment.Value, jean.Value, "Jean Pierre", false, "primary")],
            items[0].GetProperty("holders").EnumerateArray().Select(HolderFields));
        Assert.Empty(items[1].GetProperty("holders").EnumerateArray());
    }

    [Fact]
    public async Task ListPositions_FiltersByUnit_WithOrWithoutItsSubUnits()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var bank = await UnitAsync(demo, "BNK");
        var branch = await SubUnitAsync(demo, bank, "PV", "Agence de Pétion-Ville");
        var team = await SubUnitAsync(demo, branch, "CRE", "Crédit");
        var sibling = await SubUnitAsync(demo, bank, "CAP", "Agence du Cap");
        await PositionAsync(demo, bank, "DG");
        await PositionAsync(demo, branch, "DIR");
        await PositionAsync(demo, team, "ANA");
        await PositionAsync(demo, sibling, "CAI");
        var acmeUnit = await UnitAsync(acme, "PV");
        await PositionAsync(acme, acmeUnit, "ACME");

        Assert.Equal(["DIR"], await CodesAsync(demo, $"unitId={branch}"));
        Assert.Equal(["ANA", "DIR"], await CodesAsync(demo, $"unitId={branch}&includeSubUnits=true"));
        Assert.Equal(["ANA", "CAI", "DG", "DIR"], await CodesAsync(demo, $"unitId={bank}&includeSubUnits=true"));
        Assert.Empty(await CodesAsync(demo, $"unitId={acmeUnit}&includeSubUnits=true"));
        Assert.Empty(await CodesAsync(demo, $"unitId={acmeUnit}"));
        Assert.Empty(await CodesAsync(demo, $"unitId={OrgUnitId.New()}&includeSubUnits=true"));
    }

    [Fact]
    public async Task ListPositions_FiltersByVacant_ActivePositionsWithoutACurrentHolder_AndLeavesArchivedOnesOut()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var held = await PositionAsync(host, branch, "HELD");
        var later = await PositionAsync(host, branch, "LATER");
        var left = await PositionAsync(host, branch, "LEFT");
        await PositionAsync(host, branch, "NONE");
        var archived = await PositionAsync(host, branch, "ARC");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{archived}/archive");
        await AssignAsync(host, held, await UserAsync(host, "Marie Joseph"));
        await AssignAsync(host, later, await UserAsync(host, "Jean Pierre"), startsAt: Future);
        await AssignAsync(host, left, await UserAsync(host, "Rose Michel"), startsAt: Past, endsAt: "2025-06-30T00:00:00Z");

        Assert.Equal(["HELD", "LATER", "LEFT", "NONE"], await CodesAsync(host, string.Empty));
        Assert.Equal(["ARC", "HELD", "LATER", "LEFT", "NONE"], await CodesAsync(host, "includeArchived=true"));
        Assert.Equal(["LATER", "LEFT", "NONE"], await CodesAsync(host, "vacant=true"));
        Assert.Equal(["LATER", "LEFT", "NONE"], await CodesAsync(host, "vacant=true&includeArchived=true"));
        Assert.Equal(["HELD"], await CodesAsync(host, "vacant=false"));
    }

    [Fact]
    public async Task ListPositions_Search_FindsAPartOfTheTitleOrTheCode_WhateverTheCaseAndTheAccents_AndTakesWildcardsLiterally()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        await TitledPositionAsync(host, branch, "CAI-PV", "Caissière principale");
        await TitledPositionAsync(host, branch, "CRE-PV", "Chargé de crédit");
        await TitledPositionAsync(host, branch, "DIR_PV", "Directeur");
        await TitledPositionAsync(host, branch, "DIRXPV", "Directeur adjoint");
        await TitledPositionAsync(host, branch, "TAUX", "Objectif 100%");

        Assert.Equal(["CAI-PV"], await CodesAsync(host, "search=caissiere"));
        Assert.Equal(["CAI-PV"], await CodesAsync(host, "search=CAISSIÈRE"));
        Assert.Equal(["CRE-PV"], await CodesAsync(host, $"search={Uri.EscapeDataString(" CRÉDIT ")}"));
        Assert.Equal(["CAI-PV", "CRE-PV"], await CodesAsync(host, "search=-pv"));
        Assert.Equal(["DIR_PV"], await CodesAsync(host, "search=r_p"));
        Assert.Equal(["TAUX"], await CodesAsync(host, $"search={Uri.EscapeDataString("%")}"));
        Assert.Empty(await CodesAsync(host, "search=xyz"));
    }

    [Fact]
    public async Task ListPositions_PagesByTitleThenId_AndACursorStaysRight_WhenPositionsAreAddedBetweenTwoPages()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        await TitledPositionAsync(host, branch, "ANA", "Analyste");
        await TitledPositionAsync(host, branch, "CAI1", "Caissier");
        await TitledPositionAsync(host, branch, "CAI2", "Caissier");
        await TitledPositionAsync(host, branch, "DIR", "Directeur");
        await TitledPositionAsync(host, branch, "GUI", "Guichetier");

        var first = await GetOkAsync(host, $"{Positions}?pageSize=2");
        Assert.Equal(["ANA", "CAI1"], Items(first).Select(position => position.GetProperty("code").GetString()));

        // One before the cursor, which the next pages never show, and one after it, which they do.
        await TitledPositionAsync(host, branch, "AGT", "Agent");
        await TitledPositionAsync(host, branch, "CPT", "Comptable");

        var second = await GetOkAsync(host, $"{Positions}?pageSize=2&cursor={Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!)}");
        var third = await GetOkAsync(host, $"{Positions}?pageSize=2&cursor={Uri.EscapeDataString(second.GetProperty("nextCursor").GetString()!)}");

        Assert.Equal(["CAI2", "CPT"], Items(second).Select(position => position.GetProperty("code").GetString()));
        Assert.Equal(["DIR", "GUI"], Items(third).Select(position => position.GetProperty("code").GetString()));
        Assert.Equal(JsonValueKind.Null, third.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task GetPosition_IsThePosition_WithItsHoldersCurrentFutureAndPast_AndNoWithdrawnAssignment()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var general = await PositionAsync(host, bank, "DG");
        var director = await TitledPositionAsync(host, branch, "DIR-PV", "Directeur d'agence", reportsTo: general);
        await SendOkAsync(host, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
        var marie = await AssignAsync(host, director, await UserAsync(host, "Marie Joseph"), startsAt: Past);
        var lucieUser = await UserAsync(host, "Lucie Noël");
        var lucie = await AssignAsync(host, director, lucieUser, kind: "acting");
        var anne = await AssignAsync(host, director, await UserAsync(host, "Anne Louis"), startsAt: "2031-01-01T00:00:00Z");
        var rose = await AssignAsync(host, director, await UserAsync(host, "Rose Michel"), startsAt: Future);
        var jean = await AssignAsync(host, director, await UserAsync(host, "Jean Pierre"), startsAt: "2024-01-01T00:00:00Z", endsAt: "2025-01-01T00:00:00Z");
        var pierre = await AssignAsync(host, director, await UserAsync(host, "Pierre Paul"), startsAt: "2023-01-01T00:00:00Z", endsAt: "2026-01-31T00:00:00Z");
        var withdrawn = await AssignAsync(host, director, await UserAsync(host, "Paul Jean"), startsAt: "2032-01-01T00:00:00Z");
        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{withdrawn}/end");
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{lucieUser}'", Ct);

        var position = await GetOkAsync(host, $"{Positions}/{director}");

        Assert.Equal(
            (director.Value, "DIR-PV", "Directeur d'agence", branch.Value, "Agence de Pétion-Ville", true, general.Value, "active"),
            (position.GetProperty("id").GetGuid(), position.GetProperty("code").GetString(), position.GetProperty("title").GetString(),
             position.GetProperty("unit").GetProperty("id").GetGuid(), position.GetProperty("unit").GetProperty("name").GetString(),
             position.GetProperty("isHead").GetBoolean(), position.GetProperty("reportsTo").GetProperty("id").GetGuid(), position.GetProperty("status").GetString()));
        Assert.Equal([marie.Value, lucie.Value], AssignmentIds(position, "current"));
        Assert.Equal([rose.Value, anne.Value], AssignmentIds(position, "future"));
        Assert.Equal([pierre.Value, jean.Value], AssignmentIds(position, "past"));
        var acting = position.GetProperty("current")[1];
        Assert.Equal(("Lucie Noël", true, "acting"), (acting.GetProperty("user").GetProperty("displayName").GetString(),
            acting.GetProperty("user").GetProperty("isDeactivated").GetBoolean(), acting.GetProperty("kind").GetString()));
        Assert.Equal(("2026-01-31T00:00:00+00:00", "2023-01-01T00:00:00+00:00"),
            (position.GetProperty("past")[0].GetProperty("endsAt").GetString(), position.GetProperty("past")[0].GetProperty("startsAt").GetString()));
    }

    [Fact]
    public async Task GetPosition_NamesItsReportingLines_WithTheirUnits_AndLeavesTheArchivedReportsOut()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var delmas = await SubUnitAsync(host, bank, "DEL", "Agence de Delmas");
        var petion = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var general = await TitledPositionAsync(host, bank, "DG", "Directeur général");
        var director = await TitledPositionAsync(host, petion, "DIR-PV", "Directeur d'agence", reportsTo: general);
        var other = await TitledPositionAsync(host, delmas, "DIR-DEL", "Directeur d'agence", reportsTo: general);
        var assistant = await TitledPositionAsync(host, bank, "AST", "Assistante", reportsTo: general);
        var archived = await TitledPositionAsync(host, bank, "ARC", "Archiviste", reportsTo: general);
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{archived}/archive");
        await TitledPositionAsync(host, petion, "CAI-PV", "Caissier", reportsTo: director);

        var top = await GetOkAsync(host, $"{Positions}/{general}");
        var middle = await GetOkAsync(host, $"{Positions}/{director}");

        // By title, then in the order they were created: the ids are in that order.
        Assert.Equal(
            [
                (assistant.Value, "AST", "Assistante", bank.Value, "Unité BNK"),
                (director.Value, "DIR-PV", "Directeur d'agence", petion.Value, "Agence de Pétion-Ville"),
                (other.Value, "DIR-DEL", "Directeur d'agence", delmas.Value, "Agence de Delmas"),
            ],
            top.GetProperty("reports").EnumerateArray().Select(LineFields));
        Assert.Equal(JsonValueKind.Null, top.GetProperty("reportsTo").ValueKind);
        Assert.Equal((general.Value, "DG", "Directeur général", bank.Value, "Unité BNK"), LineFields(middle.GetProperty("reportsTo")));
        Assert.Equal(["CAI-PV"], middle.GetProperty("reports").EnumerateArray().Select(report => report.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task AnotherTenantsPositions_NeverAppear_AndOneOfThem_IsNotFound()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await PositionAsync(demo, await UnitAsync(demo, "PV"), "DEMO");
        var acmePosition = await PositionAsync(acme, await UnitAsync(acme, "CAP"), "ACME");

        using var other = await demo.SendAsync(HttpMethod.Get, $"{Positions}/{acmePosition}", TestUser.Reader());

        Assert.Equal(["DEMO"], await CodesAsync(demo, "includeArchived=true"));
        Assert.Equal("organization.position.not_found", (await ReadProblemAsync(other, 404)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task WithoutASession_Is401()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var position = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");

        using var list = await host.SendAsync(HttpMethod.Get, Positions, user: null);
        using var one = await host.SendAsync(HttpMethod.Get, $"{Positions}/{position}", user: null);

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (list.StatusCode, one.StatusCode));
    }

    [Fact]
    public async Task AnInvalidRequest_Is400_WithEachFieldsCode()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var tooLong = new string('a', 101);

        Assert.Equal([("pageSize", "validation.range")], await FieldCodesAsync(host, "pageSize=0"));
        Assert.Equal([("pageSize", "validation.range")], await FieldCodesAsync(host, "pageSize=101"));
        Assert.Equal([("cursor", "validation.format")], await FieldCodesAsync(host, "cursor=not-a-cursor"));
        Assert.Equal([("cursor", "validation.format")], await FieldCodesAsync(host, $"cursor={Uri.EscapeDataString(Convert.ToBase64String("short"u8))}"));
        Assert.Equal([("unitId", "validation.required")], await FieldCodesAsync(host, "includeSubUnits=true"));
        Assert.Equal([("search", "validation.length")], await FieldCodesAsync(host, "search=%20%20"));
        Assert.Equal([("search", "validation.length")], await FieldCodesAsync(host, $"search={tooLong}"));
        Assert.Equal([("search", "validation.format")], await FieldCodesAsync(host, "search=a%00b"));
        var nul = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{Guid.CreateVersion7():D}Caissier\0"));
        Assert.Equal([("cursor", "validation.format")], await FieldCodesAsync(host, $"cursor={nul}"));

        using var unit = await host.SendAsync(HttpMethod.Get, $"{Positions}?unitId=not-an-id", TestUser.Reader());
        using var id = await host.SendAsync(HttpMethod.Get, $"{Positions}/not-an-id", TestUser.Reader());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(unit, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(id, 400)).GetProperty("code").GetString());
    }

    internal static async Task<PositionId> TitledPositionAsync(ApiHost host, OrgUnitId unit, string code, string title, PositionId? reportsTo = null)
    {
        using var response = await host.SendAsync(
            HttpMethod.Post, Positions, TestUser.Admin(), new { unitId = unit.Value, code, title, reportsToId = reportsTo?.Value });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return PositionId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
    }

    // The codes of the first page, which holds every position of these tests.
    private static async Task<List<string?>> CodesAsync(ApiHost host, string query) =>
        [.. Items(await GetOkAsync(host, $"{Positions}?{query}")).Select(position => position.GetProperty("code").GetString())];

    private static async Task<List<(string Field, string? Code)>> FieldCodesAsync(ApiHost host, string query)
    {
        using var response = await host.SendAsync(HttpMethod.Get, $"{Positions}?{query}", TestUser.Reader());
        var problem = await ReadProblemAsync(response, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString()))];
    }

    private static List<Guid> AssignmentIds(JsonElement position, string group) =>
        [.. position.GetProperty(group).EnumerateArray().Select(holder => holder.GetProperty("assignmentId").GetGuid())];

    private static (Guid Id, string? Code, string? Title, Guid UnitId, string? UnitName) LineFields(JsonElement position) =>
    (
        position.GetProperty("id").GetGuid(),
        position.GetProperty("code").GetString(),
        position.GetProperty("title").GetString(),
        position.GetProperty("unit").GetProperty("id").GetGuid(),
        position.GetProperty("unit").GetProperty("name").GetString()
    );

    private static (Guid Id, string? Code, string? Title, Guid UnitId, string? UnitCode, string? UnitName, bool IsHead, Guid? ReportsTo, string? Status)
        PositionFields(JsonElement position) =>
    (
        position.GetProperty("id").GetGuid(),
        position.GetProperty("code").GetString(),
        position.GetProperty("title").GetString(),
        position.GetProperty("unit").GetProperty("id").GetGuid(),
        position.GetProperty("unit").GetProperty("code").GetString(),
        position.GetProperty("unit").GetProperty("name").GetString(),
        position.GetProperty("isHead").GetBoolean(),
        position.GetProperty("reportsTo").ValueKind == JsonValueKind.Null ? null : position.GetProperty("reportsTo").GetProperty("id").GetGuid(),
        position.GetProperty("status").GetString()
    );
}
