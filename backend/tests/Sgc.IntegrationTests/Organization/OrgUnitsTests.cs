using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The org units' writes (task B2): <c>POST /api/v1/organization/units</c>, <c>PUT /{id}</c>, <c>POST /{id}/move</c> and <c>POST /{id}/archive</c>.
/// Only a user with <c>organization.structure.manage</c> (Tenant Admin's: <c>TestUser.Admin()</c>) makes them, in the request's tenant, and the stored paths
/// keep the tree whole. What the audit log records is in <see cref="OrgUnitFactsTests"/>.
/// </summary>
public sealed class OrgUnitsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Units = "/api/v1/organization/units";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_AtTheTopAndUnderAParent_Returns201WithTheUnit_AndStoresItsPathFromTheTop()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var top = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { code = "DG", name = " Direction générale ", type = "Direction " });
        var dg = await ReadJsonAsync(top);
        using var child = await host.SendAsync(
            HttpMethod.Post, Units, TestUser.Admin(), new { parentId = IdOf(dg).Value, code = "Drh", name = "Ressources humaines", type = "Direction" });
        var drh = await ReadJsonAsync(child);

        Assert.Equal(HttpStatusCode.Created, top.StatusCode);
        Assert.Equal($"{Units}/{IdOf(dg)}", top.Headers.Location?.OriginalString);
        Assert.Equal((null, "DG", "Direction générale", "Direction", "active"), Fields(dg));
        Assert.Equal(HttpStatusCode.Created, child.StatusCode);
        Assert.Equal((IdOf(dg), "Drh", "Ressources humaines", "Direction", "active"), Fields(drh));
        Assert.Equal(
            [("DG", Label(IdOf(dg))), ("Drh", $"{Label(IdOf(dg))}.{Label(IdOf(drh))}")],
            (await StoredAsync(host)).Select(unit => (unit.Code, unit.Path)).Order());
    }

    [Fact]
    public async Task Change_Returns200WithTheNewDetails_AndKeepsTheUnitsPlace()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var dg = await CreateAsync(host, null, "DG");
        var drh = await CreateAsync(host, dg, "DRH");

        using var response = await host.SendAsync(
            HttpMethod.Put, $"{Units}/{drh}", TestUser.Admin(), new { code = "RH", name = "  Capital humain ", type = "Département" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((dg, "RH", "Capital humain", "Département", "active"), Fields(await ReadJsonAsync(response)));
        var stored = Assert.Single(await StoredAsync(host), unit => unit.Id == drh);
        Assert.Equal(("RH", "Capital humain", "Département", $"{Label(dg)}.{Label(drh)}"), (stored.Code, stored.Name, stored.Type, stored.Path));
    }

    [Fact]
    public async Task Move_RewritesTheWholeSubtreesPaths_SoTheNewParentsSubtreeHoldsIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");
        var team = await CreateAsync(host, payroll, "PAIE-1");
        var finance = await CreateAsync(host, null, "FIN");

        using var response = await host.SendAsync(HttpMethod.Post, $"{Units}/{payroll}/move", TestUser.Admin(), new { parentId = finance.Value });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(finance, Fields(await ReadJsonAsync(response)).ParentId);
        Assert.Equal(["FIN", "PAIE", "PAIE-1"], await SubtreeAsync(host, "FIN"));
        Assert.Equal(["RH"], await SubtreeAsync(host, "RH"));
        Assert.Equal($"{Label(finance)}.{Label(payroll)}.{Label(team)}", Assert.Single(await StoredAsync(host), unit => unit.Id == team).Path);
        await AssertTreeIsWholeAsync(host);
    }

    [Fact]
    public async Task Move_ToTheTop_MakesItATopLevelUnit_WithItsSubtree()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");
        var team = await CreateAsync(host, payroll, "PAIE-1");

        using var response = await host.SendAsync(HttpMethod.Post, $"{Units}/{payroll}/move", TestUser.Admin(), new { parentId = (Guid?)null });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(Fields(await ReadJsonAsync(response)).ParentId);
        var stored = await StoredAsync(host);
        var moved = Assert.Single(stored, unit => unit.Id == payroll);
        Assert.Equal((null, Label(payroll)), (moved.ParentId, moved.Path));
        Assert.Equal($"{Label(payroll)}.{Label(team)}", Assert.Single(stored, unit => unit.Id == team).Path);
        Assert.Equal(["RH"], await SubtreeAsync(host, "RH"));
        await AssertTreeIsWholeAsync(host);
    }

    [Fact]
    public async Task Move_UnderItselfOrOneOfItsDescendants_Gets409_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");
        var team = await CreateAsync(host, payroll, "PAIE-1");
        var before = await StoredAsync(host);

        foreach (var parent in new[] { hr, payroll, team })
        {
            using var response = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", TestUser.Admin(), new { parentId = parent.Value });
            Assert.Equal("organization.unit.move_into_own_subtree", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task Create_PastTheTwentiethLevel_Gets409_AndSavesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var chain = await CreateChainAsync(host, "N", 20);

        using var response = await host.SendAsync(
            HttpMethod.Post, Units, TestUser.Admin(), new { parentId = chain[^1].Value, code = "TROP", name = "Trop bas", type = "Service" });

        Assert.Equal("organization.unit.too_deep", (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
        Assert.Equal(20, (await StoredAsync(host)).Count);
    }

    [Fact]
    public async Task Move_ThatTakesASubUnitPastTheTwentiethLevel_Gets409_EvenAnArchivedOne_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var chain = await CreateChainAsync(host, "N", 18);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");
        var team = await CreateAsync(host, payroll, "PAIE-1");
        using var archived = await host.SendAsync(HttpMethod.Post, $"{Units}/{team}/archive", TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        var before = await StoredAsync(host);

        // RH on the 19th level, PAIE on the 20th, PAIE-1 on the 21st.
        using var refused = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", TestUser.Admin(), new { parentId = chain[17].Value });

        Assert.Equal("organization.unit.too_deep", (await ReadProblemAsync(refused, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));

        // One level up, they fit.
        using var moved = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", TestUser.Admin(), new { parentId = chain[16].Value });

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(20, Assert.Single(await StoredAsync(host), unit => unit.Id == team).Path.Split('.').Length);
        await AssertTreeIsWholeAsync(host);
    }

    [Fact]
    public async Task Archive_Returns200WithTheArchivedUnit_AndItsCodeIsFreeAgain_WhateverTheCase()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");

        using var response = await host.SendAsync(HttpMethod.Post, $"{Units}/{payroll}/archive", TestUser.Admin());
        using var reused = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { parentId = hr.Value, code = "paie", name = "Paie", type = "Service" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((hr, "PAIE", "Unité PAIE", "Service", "archived"), Fields(await ReadJsonAsync(response)));
        Assert.Equal(HttpStatusCode.Created, reused.StatusCode);
        Assert.Equal(
            [("active", "paie"), ("archived", "PAIE")],
            (await StoredAsync(host)).Where(unit => unit.Id != hr).Select(unit => (unit.Status, unit.Code)).Order());
    }

    [Fact]
    public async Task Archive_WithAnActiveSubUnit_Gets409NotEmpty_ButAnArchivedSubUnitDoesntBlockIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");

        using var blocked = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/archive", TestUser.Admin());
        Assert.Equal("organization.unit.not_empty", (await ReadProblemAsync(blocked, 409)).GetProperty("code").GetString());

        using var child = await host.SendAsync(HttpMethod.Post, $"{Units}/{payroll}/archive", TestUser.Admin());
        using var parent = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/archive", TestUser.Admin());

        Assert.Equal(HttpStatusCode.OK, child.StatusCode);
        Assert.Equal(HttpStatusCode.OK, parent.StatusCode);
        Assert.All(await StoredAsync(host), unit => Assert.Equal("archived", unit.Status));
    }

    [Fact]
    public async Task AnArchivedUnit_RefusesEveryWrite_AndCantBeAParent_With409()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var old = await CreateAsync(host, null, "OLD");
        var hr = await CreateAsync(host, null, "RH");
        using (var archive = await host.SendAsync(HttpMethod.Post, $"{Units}/{old}/archive", TestUser.Admin()))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        var before = await StoredAsync(host);

        using var change = await host.SendAsync(HttpMethod.Put, $"{Units}/{old}", TestUser.Admin(), new { code = "OLD2", name = "Ancienne", type = "Direction" });
        using var move = await host.SendAsync(HttpMethod.Post, $"{Units}/{old}/move", TestUser.Admin(), new { parentId = hr.Value });
        using var archiveAgain = await host.SendAsync(HttpMethod.Post, $"{Units}/{old}/archive", TestUser.Admin());
        using var createUnder = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { parentId = old.Value, code = "SUB", name = "Sous-unité", type = "Service" });
        using var moveUnder = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", TestUser.Admin(), new { parentId = old.Value });

        Assert.Equal("organization.unit.archived", (await ReadProblemAsync(change, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.archived", (await ReadProblemAsync(move, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.archived", (await ReadProblemAsync(archiveAgain, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.parent_archived", (await ReadProblemAsync(createUnder, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.parent_archived", (await ReadProblemAsync(moveUnder, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task ACodeAnotherActiveUnitHas_WhateverTheCase_Gets409_OnCreateAndOnChange()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var drh = await CreateAsync(host, null, "DRH");
        var fin = await CreateAsync(host, null, "FIN");

        using var create = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { code = "drh", name = "Doublon", type = "Direction" });
        using var change = await host.SendAsync(HttpMethod.Put, $"{Units}/{fin}", TestUser.Admin(), new { code = "Drh", name = "Finances", type = "Direction" });
        using var ownCase = await host.SendAsync(HttpMethod.Put, $"{Units}/{drh}", TestUser.Admin(), new { code = "Drh", name = "Unit DRH", type = "Direction" });

        Assert.Equal("organization.unit.code_taken", (await ReadProblemAsync(create, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.code_taken", (await ReadProblemAsync(change, 409)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, ownCase.StatusCode);
        Assert.Equal(["Drh", "FIN"], (await StoredAsync(host)).Select(unit => unit.Code).Order());
    }

    [Fact]
    public async Task WithoutThePermission_EachWriteGets403WithItsCode_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");
        var before = await StoredAsync(host);
        var reader = TestUser.Reader();

        foreach (var (method, path, body) in Writes(hr, payroll))
        {
            using var response = await host.SendAsync(method, path, reader, body);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task WithoutASession_EachWriteGets401()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");

        foreach (var (method, path, body) in Writes(hr, payroll))
        {
            using var response = await host.SendAsync(method, path, user: null, body);
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(response, 401)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task WithoutTheCsrfHeader_EachWriteGets403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");

        foreach (var (method, path, body) in Writes(hr, payroll))
        {
            using var response = await host.SendAsync(method, path, TestUser.Admin(), body, csrf: false);
            Assert.Equal("csrf.header_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task AnotherTenantsUnit_IsNotFound_AsAUnitOrAsAParent_AndStaysAsItWas()
    {
        // Two Hosts on one database, each resolving every request to its own tenant: Acme's administrator can't reach the demo tenant's units.
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var demoUnit = await CreateAsync(demo, null, "DG");
        var acmeUnit = await CreateAsync(acme, null, "DG");
        var before = await StoredAsync(demo);

        using var change = await acme.SendAsync(HttpMethod.Put, $"{Units}/{demoUnit}", TestUser.Admin(), new { code = "X", name = "X", type = "X" });
        using var move = await acme.SendAsync(HttpMethod.Post, $"{Units}/{demoUnit}/move", TestUser.Admin(), new { parentId = (Guid?)null });
        using var archive = await acme.SendAsync(HttpMethod.Post, $"{Units}/{demoUnit}/archive", TestUser.Admin());
        using var createUnder = await acme.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { parentId = demoUnit.Value, code = "SUB", name = "Sous", type = "T" });
        using var moveUnder = await acme.SendAsync(HttpMethod.Post, $"{Units}/{acmeUnit}/move", TestUser.Admin(), new { parentId = demoUnit.Value });

        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(change, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(move, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(archive, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.parent_not_found", (await ReadProblemAsync(createUnder, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.parent_not_found", (await ReadProblemAsync(moveUnder, 404)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(demo));

        // Codes are unique per tenant: both have a DG.
        Assert.Equal(2, before.Count(unit => unit.Code == "DG"));
    }

    [Fact]
    public async Task AnUnknownUnitOrParent_IsNotFound()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var unknown = OrgUnitId.New();

        using var change = await host.SendAsync(HttpMethod.Put, $"{Units}/{unknown}", TestUser.Admin(), new { code = "X", name = "X", type = "X" });
        using var archive = await host.SendAsync(HttpMethod.Post, $"{Units}/{unknown}/archive", TestUser.Admin());
        using var createUnder = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { parentId = unknown.Value, code = "SUB", name = "Sous", type = "T" });
        using var moveUnder = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", TestUser.Admin(), new { parentId = unknown.Value });

        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(change, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.not_found", (await ReadProblemAsync(archive, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.parent_not_found", (await ReadProblemAsync(createUnder, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.unit.parent_not_found", (await ReadProblemAsync(moveUnder, 404)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnInvalidRequest_Gets400_WithAFieldCodeEach_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var hr = await CreateAsync(host, null, "RH");
        var payroll = await CreateAsync(host, hr, "PAIE");
        var before = await StoredAsync(host);

        using var missing = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { });
        using var invalid = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { code = "R H", name = new string('n', 151), type = "Ty\u0000pe" });
        using var change = await host.SendAsync(HttpMethod.Put, $"{Units}/{hr}", TestUser.Admin(), new { code = "RH\n", name = " ", type = "Direction" });
        using var badId = await host.SendAsync(HttpMethod.Post, $"{Units}/not-an-id/archive", TestUser.Admin());
        using var badParent = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", TestUser.Admin(), new { parentId = "00000000-0000-0000-0000-000000000000" });

        // A null parent moves the unit to the top, so a body that leaves the parent out is refused rather than read as null.
        using var noParent = await host.SendAsync(HttpMethod.Post, $"{Units}/{payroll}/move", TestUser.Admin(), new { });

        Assert.Equal(
            [("code", "validation.required"), ("name", "validation.required"), ("type", "validation.required")],
            FieldCodes(await ReadProblemAsync(missing, 400)));
        Assert.Equal(
            [("code", "validation.format"), ("name", "validation.length"), ("type", "validation.format")],
            FieldCodes(await ReadProblemAsync(invalid, 400)));
        Assert.Equal([("code", "validation.format"), ("name", "validation.required")], FieldCodes(await ReadProblemAsync(change, 400)));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badParent, 400)).GetProperty("code").GetString());
        Assert.Equal([("parentId", "validation.required")], FieldCodes(await ReadProblemAsync(noParent, 400)));
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task TwoMovesAtOnceThatWouldMakeACycle_OneGets409_AndTheTreeStaysATree()
    {
        // Each move is fine alone; together they'd hang A under B and B under A. The structure lock serializes them, so the second sees the first.
        await using var host = await ApiHost.StartAsync(roles);

        for (var round = 0; round < 5; round++)
        {
            var a = await CreateAsync(host, null, $"A{round}");
            var b = await CreateAsync(host, null, $"B{round}");

            var moves = await Task.WhenAll(
                host.SendAsync(HttpMethod.Post, $"{Units}/{a}/move", TestUser.Admin(), new { parentId = b.Value }),
                host.SendAsync(HttpMethod.Post, $"{Units}/{b}/move", TestUser.Admin(), new { parentId = a.Value }));

            try
            {
                Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], moves.Select(move => move.StatusCode).Order());
                var refused = Assert.Single(moves, move => move.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal("organization.unit.move_into_own_subtree", (await ReadJsonAsync(refused)).GetProperty("code").GetString());
            }
            finally
            {
                foreach (var move in moves)
                {
                    move.Dispose();
                }
            }
        }

        await AssertTreeIsWholeAsync(host);
    }

    [Fact]
    public async Task AMoveAndACreateAtOnceThatWouldGoPastTheTwentiethLevel_OneGets409()
    {
        // Each is fine alone: the move leaves BAS on the 20th level, and the create puts a unit under BAS. The structure lock serializes them.
        await using var host = await ApiHost.StartAsync(roles);
        var chain = await CreateChainAsync(host, "N", 18);

        for (var round = 0; round < 5; round++)
        {
            var top = await CreateAsync(host, null, $"HAUT{round}");
            var low = await CreateAsync(host, top, $"BAS{round}");

            var writes = await Task.WhenAll(
                host.SendAsync(HttpMethod.Post, $"{Units}/{top}/move", TestUser.Admin(), new { parentId = chain[^1].Value }),
                host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { parentId = low.Value, code = $"SOUS{round}", name = "Sous", type = "Service" }));

            try
            {
                Assert.Single(writes, write => write.IsSuccessStatusCode);
                var refused = Assert.Single(writes, write => write.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal("organization.unit.too_deep", (await ReadJsonAsync(refused)).GetProperty("code").GetString());
            }
            finally
            {
                foreach (var write in writes)
                {
                    write.Dispose();
                }
            }
        }

        Assert.All(await StoredAsync(host), unit => Assert.InRange(unit.Path.Split('.').Length, 1, 20));
        await AssertTreeIsWholeAsync(host);
    }

    [Fact]
    public async Task TwoCreatesAtOnceWithOneCode_OneGets409()
    {
        await using var host = await ApiHost.StartAsync(roles);

        var creates = await Task.WhenAll(Enumerable.Range(0, 4).Select(index =>
            host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { code = index % 2 == 0 ? "DG" : "dg", name = $"Direction {index}", type = "Direction" })));

        try
        {
            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict], creates.Select(create => create.StatusCode).Order());
        }
        finally
        {
            foreach (var create in creates)
            {
                create.Dispose();
            }
        }

        Assert.Single(await StoredAsync(host));
    }

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Writes(OrgUnitId parent, OrgUnitId unit) =>
    [
        (HttpMethod.Post, Units, new { parentId = parent.Value, code = "NEW", name = "Nouvelle", type = "Service" }),
        (HttpMethod.Put, $"{Units}/{unit}", new { code = "PAIE2", name = "Paie", type = "Service" }),
        (HttpMethod.Post, $"{Units}/{unit}/move", new { parentId = (Guid?)null }),
        (HttpMethod.Post, $"{Units}/{unit}/archive", null),
    ];

    private static async Task<OrgUnitId> CreateAsync(ApiHost host, OrgUnitId? parent, string code)
    {
        using var response = await host.SendAsync(HttpMethod.Post, Units, TestUser.Admin(), new { parentId = parent?.Value, code, name = $"Unité {code}", type = "Service" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return IdOf(await ReadJsonAsync(response));
    }

    // Units each under the one before, from the top.
    private static async Task<List<OrgUnitId>> CreateChainAsync(ApiHost host, string code, int levels)
    {
        var chain = new List<OrgUnitId>();
        for (var level = 1; level <= levels; level++)
        {
            chain.Add(await CreateAsync(host, level == 1 ? null : chain[^1], $"{code}{level}"));
        }

        return chain;
    }

    private static OrgUnitId IdOf(JsonElement unit) => OrgUnitId.From(unit.GetProperty("id").GetGuid());

    private static (OrgUnitId? ParentId, string? Code, string? Name, string? Type, string? Status) Fields(JsonElement unit) =>
    (
        unit.GetProperty("parentId").ValueKind == JsonValueKind.Null ? null : OrgUnitId.From(unit.GetProperty("parentId").GetGuid()),
        unit.GetProperty("code").GetString(),
        unit.GetProperty("name").GetString(),
        unit.GetProperty("type").GetString(),
        unit.GetProperty("status").GetString()
    );

    private static string Label(OrgUnitId unit) => unit.Value.ToString("N");

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    // Every tenant's rows, read past row-level security, in a stable order.
    private static async Task<List<StoredUnit>> StoredAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT id, parent_id, path::text, code, name, type, status, tenant_id FROM organization.org_units ORDER BY id",
            reader => new StoredUnit(
                OrgUnitId.From(reader.GetGuid(0)),
                reader.IsDBNull(1) ? null : OrgUnitId.From(reader.GetGuid(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6).ToLowerInvariant(),
                reader.GetGuid(7)),
            Ct);

    // The codes in the subtree of the unit with this code, found as ltree finds it: path <@ the unit's path.
    private static async Task<List<string>> SubtreeAsync(ApiHost host, string code) =>
        (await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"""
            SELECT descendant.code FROM organization.org_units descendant
            WHERE descendant.path <@ (
                    SELECT ancestor.path FROM organization.org_units ancestor WHERE ancestor.code = '{code}' AND ancestor.tenant_id = '{host.TenantId}')
              AND descendant.tenant_id = '{host.TenantId}'
            """,
            reader => reader.GetString(0),
            Ct)).Order().ToList();

    // Each unit's path is its parent's path and its own id, so the tree has no cycle and no unit keeps a stale path.
    private static async Task AssertTreeIsWholeAsync(ApiHost host)
    {
        var units = (await StoredAsync(host)).ToDictionary(unit => unit.Id);
        Assert.All(units.Values, unit => Assert.Equal(
            unit.ParentId is { } parent ? $"{units[parent].Path}.{Label(unit.Id)}" : Label(unit.Id),
            unit.Path));
    }

    private sealed record StoredUnit(OrgUnitId Id, OrgUnitId? ParentId, string Path, string Code, string Name, string Type, string Status, Guid TenantId);
}
