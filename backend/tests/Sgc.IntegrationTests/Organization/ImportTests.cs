using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.OrganizationQueriesTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The import of the org chart from CSV files (task B7): <c>POST /api/v1/organization/import</c> takes the files <c>units</c> and <c>positions</c>,
/// as a multipart form, and <c>dryRun</c>. It reports what each file's rows do, and each error with its line and column.
/// A dry run saves nothing, a commit with one error saves nothing, and importing the same files twice changes nothing the second time.
/// The people file (B8) has its own tests, <see cref="ImportPeopleTests"/>.
/// </summary>
public sealed class ImportTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Import = "/api/v1/organization/import";

    // As Excel saves "CSV UTF-8" in French: a BOM, semicolons and CRLF. A quoted name holds a semicolon.
    private const string UnitsCsv =
        "\uFEFFcode;name;type;parent_code\r\nAG-PV;Agence de Pétion-Ville;Agence;RES\r\nDG;Direction générale;Direction;\r\nRES;\"Réseau; agences\";Direction;DG\r\n";

    // Commas and LF, codes in another case than the units file's, unit_head in French and as a checkbox.
    private const string PositionsCsv =
        "code,title,unit_code,reports_to_code,unit_head\nCAI-PV,Caissier,AG-PV,DIR-PV,\nDIR-PV,Directrice d'agence,ag-pv,DIR-RES,oui\nDIR-RES,Directeur du réseau,res,,x\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ACommit_SavesEveryRow_AndReportsWhatTheyDid()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(UnitsCsv, PositionsCsv, dryRun: false));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertJson(
            $$"""
            {"saved":true,
             "units":{"sha256":"{{Sha256(UnitsCsv)}}","created":3,"updated":0,"unchanged":0},
             "positions":{"sha256":"{{Sha256(PositionsCsv)}}","created":3,"updated":0,"unchanged":0},
             "people":null,
             "errors":[]}
            """,
            await ReadJsonAsync(response));
        Assert.Equal(
            [
                new StoredUnit("AG-PV", "Agence de Pétion-Ville", "Agence", "RES", 3),
                new StoredUnit("DG", "Direction générale", "Direction", null, 1),
                new StoredUnit("RES", "Réseau; agences", "Direction", "DG", 2),
            ],
            await StoredUnitsAsync(host));
        Assert.Equal(
            [
                new StoredPosition("CAI-PV", "Caissier", "AG-PV", "DIR-PV", false),
                new StoredPosition("DIR-PV", "Directrice d'agence", "AG-PV", "DIR-RES", true),
                new StoredPosition("DIR-RES", "Directeur du réseau", "RES", null, true),
            ],
            await StoredPositionsAsync(host));
    }

    [Fact]
    public async Task TheSameFilesTwice_TheSecondImportChangesNothing_AndTheAuditLogRecordsEachChangeAndBothImports()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        JsonElement second = default;

        await host.TrackAsync(async () =>
        {
            using var first = await host.SendAsync(HttpMethod.Post, Import, admin, Form(UnitsCsv, PositionsCsv, dryRun: false));
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            using var again = await host.SendAsync(HttpMethod.Post, Import, admin, Form(UnitsCsv, PositionsCsv, dryRun: false));
            second = await ReadJsonAsync(again);
        });

        AssertJson(
            $$"""
            {"saved":true,
             "units":{"sha256":"{{Sha256(UnitsCsv)}}","created":0,"updated":0,"unchanged":3},
             "positions":{"sha256":"{{Sha256(PositionsCsv)}}","created":0,"updated":0,"unchanged":3},
             "people":null,
             "errors":[]}
            """,
            second);

        // The facts of the same changes made by hand, then the import's own, twice: the second import changed nothing else.
        var entries = await host.AuditEntriesAsync();
        Assert.Equal(
            [
                ("organization.chart.imported", 2), ("organization.position.created", 3), ("organization.unit.created", 3),
                ("organization.unit.head_changed", 2),
            ],
            entries.GroupBy(entry => entry.Action).Select(group => (group.Key, group.Count())).Order());
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        var imports = entries.Where(entry => entry.Action == "organization.chart.imported").OrderBy(entry => entry.OccurredAt).ToList();
        Assert.All(imports, entry => Assert.Equal("org_chart_import", entry.SubjectType));
        AssertData(
            $$"""
            {"units":{"sha256":"{{Sha256(UnitsCsv)}}","created":3,"updated":0,"unchanged":0},
             "positions":{"sha256":"{{Sha256(PositionsCsv)}}","created":3,"updated":0,"unchanged":0},
             "people":null}
            """,
            imports[0]);
        AssertData(
            $$"""
            {"units":{"sha256":"{{Sha256(UnitsCsv)}}","created":0,"updated":0,"unchanged":3},
             "positions":{"sha256":"{{Sha256(PositionsCsv)}}","created":0,"updated":0,"unchanged":3},
             "people":null}
            """,
            imports[1]);
        Assert.Equal(2, await ChartImportsAsync(host));
    }

    [Fact]
    public async Task ADryRun_TheDefault_ReportsWhatTheRowsWouldDo_AndSavesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var byDefault = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(UnitsCsv, positions: null, dryRun: null));
        using var explicitly = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units: null, PositionsCsv, dryRun: true));

        AssertJson(
            $$"""
            {"saved":false,"units":{"sha256":"{{Sha256(UnitsCsv)}}","created":3,"updated":0,"unchanged":0},"positions":null,"people":null,"errors":[]}
            """,
            await ReadJsonAsync(byDefault));

        // Without the units file, its codes name nothing.
        var report = await ReadJsonAsync(explicitly);
        Assert.False(report.GetProperty("saved").GetBoolean());
        Assert.Equal(3, report.GetProperty("errors").GetArrayLength());
        Assert.Empty(await StoredUnitsAsync(host));
        Assert.Empty(await StoredPositionsAsync(host));
        Assert.Equal(0, await ChartImportsAsync(host));
    }

    [Fact]
    public async Task ErrorsAreReportedWithTheirFileLineAndColumn_AndACommitWithOneSavesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        const string units = "code,name,type,parent_code\nDG,Direction générale,Direction,\nRH,Ressources humaines,Direction,XX\ndg,Doublon,Direction,\nA,A,T,B\nB,B,T,A\n";
        const string positions = "code,title,unit_code,reports_to_code,unit_head\nDIR,Directeur,DG,,peut-être\n";

        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units, positions, dryRun: false));

        AssertJson(
            $$"""
            {"saved":false,
             "units":{"sha256":"{{Sha256(units)}}","created":1,"updated":0,"unchanged":0},
             "positions":{"sha256":"{{Sha256(positions)}}","created":0,"updated":0,"unchanged":0},
             "people":null,
             "errors":[
               {"file":"units","line":3,"column":"parent_code","code":"organization.import.unknown_unit"},
               {"file":"units","line":4,"column":"code","code":"organization.import.duplicate_code"},
               {"file":"units","line":5,"column":"parent_code","code":"organization.import.parent_cycle"},
               {"file":"units","line":6,"column":"parent_code","code":"organization.import.parent_cycle"},
               {"file":"positions","line":2,"column":"unit_head","code":"validation.format"}]}
            """,
            await ReadJsonAsync(response));
        Assert.Empty(await StoredUnitsAsync(host));
        Assert.Equal(0, await ChartImportsAsync(host));
    }

    [Fact]
    public async Task ATreePastTheTwentiethLevel_IsReportedByTheDryRun_AndByTheCommit_WhichSavesNothing()
    {
        // 60 levels: past about 55, Postgres can't index the path, and this commit was a 500 before the limit.
        await using var host = await ApiHost.StartAsync(roles);
        var units = "code,name,type,parent_code\n" + string.Concat(
            Enumerable.Range(1, 60).Select(level => CultureInvariant($"N{level},Niveau {level},Direction,{(level == 1 ? "" : CultureInvariant($"N{level - 1}"))}\n")));

        foreach (var dryRun in new[] { true, false })
        {
            using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units, null, dryRun));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var report = await ReadJsonAsync(response);
            Assert.False(report.GetProperty("saved").GetBoolean());
            var errors = report.GetProperty("errors").EnumerateArray().ToList();
            Assert.Equal(Enumerable.Range(22, 40), errors.Select(error => error.GetProperty("line").GetInt32()));
            Assert.All(errors, error => Assert.Equal("organization.unit.too_deep", error.GetProperty("code").GetString()));
        }

        Assert.Empty(await StoredUnitsAsync(host));
    }

    [Fact]
    public async Task AFileThatIsntCsvUtf8_OrLacksAColumn_IsReportedAlone_AndNothingIsPlanned()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var windows1252 = "code;name;type;parent_code\r\nDG;Direction générale;Direction;\r\n".Select(character => (byte)character).ToArray();

        using var notUtf8 = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(windows1252, Encoding.UTF8.GetBytes(PositionsCsv), dryRun: false));
        using var missing = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form("code,name,type\nDG,DG,T\n", null, dryRun: false));

        var report = await ReadJsonAsync(notUtf8);
        Assert.False(report.GetProperty("saved").GetBoolean());
        Assert.Equal(0, report.GetProperty("positions").GetProperty("created").GetInt32());
        AssertJson("""[{"file":"units","line":null,"column":null,"code":"csv.not_utf8"}]""", report.GetProperty("errors"));
        AssertJson("""[{"file":"units","line":1,"column":"parent_code","code":"csv.missing_column"}]""", (await ReadJsonAsync(missing)).GetProperty("errors"));
        Assert.Empty(await StoredUnitsAsync(host));
    }

    [Fact]
    public async Task AFileOfMoreThan5000Rows_IsReported()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var units = new StringBuilder("code,name,type,parent_code\n");
        for (var i = 0; i <= 5_000; i++)
        {
            units.Append(CultureInvariant($"U{i},Unité {i},Agence,\n"));
        }

        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units.ToString(), null, dryRun: false));

        AssertJson("""[{"file":"units","line":null,"column":null,"code":"csv.too_many_rows"}]""", (await ReadJsonAsync(response)).GetProperty("errors"));
    }

    [Fact]
    public async Task AFileOver2MiB_IsAValidationErrorOfItsField_AndARequestOver7MiBGets413()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var overFile = new byte[(2 * 1024 * 1024) + 1];
        Array.Fill(overFile, (byte)'a');
        var overRequest = new byte[(7 * 1024 * 1024) + 1];
        Array.Fill(overRequest, (byte)'a');

        using var file = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(Encoding.UTF8.GetBytes(UnitsCsv), overFile, dryRun: false));
        // The server refuses it from its Content-Length, before reading the body, and then closes the connection: a client that waits for
        // "100 Continue" reads the 413, where one already sending the body would meet a broken connection.
        using var request = await host.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), Form(overRequest, null, dryRun: false), headers: headers => headers.ExpectContinue = true);

        var problem = await ReadProblemAsync(file, 400);
        AssertJson("""{"positions":["organization.import.file_too_large"]}""", problem.GetProperty("errors"));
        Assert.Equal("http.payload_too_large", (await ReadProblemAsync(request, 413)).GetProperty("code").GetString());
        Assert.Empty(await StoredUnitsAsync(host));
    }

    [Fact]
    public async Task WithoutAFile400_WithABadDryRun400_WithoutThePermission403_WithoutASession401_AndWithoutTheCsrfHeader403()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var noFile = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units: (string?)null, positions: null, dryRun: false));
        using var badDryRun = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(UnitsCsv, null, dryRunText: "maybe"));
        using var reader = await host.SendAsync(HttpMethod.Post, Import, TestUser.Reader(), Form(UnitsCsv, null, dryRun: false));
        using var anonymous = await host.SendAsync(HttpMethod.Post, Import, user: null, Form(UnitsCsv, null, dryRun: false));
        using var withoutCsrf = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(UnitsCsv, null, dryRun: false), csrf: false);

        var problem = await ReadProblemAsync(noFile, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        AssertJson(
            """{"units":["organization.import.file_required"],"positions":["organization.import.file_required"],"people":["organization.import.file_required"]}""",
            problem.GetProperty("errors"));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badDryRun, 400)).GetProperty("code").GetString());
        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(reader, 403)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
        Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        Assert.Empty(await StoredUnitsAsync(host));
    }

    [Fact]
    public async Task AnotherTenantsCodes_NameNothing()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await UnitAsync(demo, "PV");

        using var positions = await acme.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), Form(null, "code,title,unit_code,reports_to_code,unit_head\nDIR,Directeur,PV,,\n", dryRun: false));
        using var units = await acme.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form("code,name,type,parent_code\nPV,Pétion-Ville,Agence,\n", null, dryRun: false));

        AssertJson(
            """[{"file":"positions","line":2,"column":"unit_code","code":"organization.import.unknown_unit"}]""",
            (await ReadJsonAsync(positions)).GetProperty("errors"));
        Assert.Equal(1, (await ReadJsonAsync(units)).GetProperty("units").GetProperty("created").GetInt32());
        Assert.Equal([new StoredUnit("PV", "Unité PV", "Agence", null, 1)], await StoredUnitsAsync(demo));
        Assert.Equal([new StoredUnit("PV", "Pétion-Ville", "Agence", null, 1)], await StoredUnitsAsync(acme));
    }

    [Fact]
    public async Task AMove_BumpsTheAuthzVersion_AndAnImportThatChangesNothingDoesnt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await UnitAsync(host, "PV");
        await UnitAsync(host, "RES");
        var before = await VersionAsync(host);
        const string move = "code,name,type,parent_code\nPV,Unité PV,Agence,RES\n";

        using var moved = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(move, null, dryRun: false));
        Assert.Equal(1, (await ReadJsonAsync(moved)).GetProperty("units").GetProperty("updated").GetInt32());
        var after = await VersionAsync(host);
        using var again = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(move, null, dryRun: false));

        Assert.True(after > before, $"The version is {after}, and was {before}: the move should have bumped it.");
        Assert.Equal(1, (await ReadJsonAsync(again)).GetProperty("units").GetProperty("unchanged").GetInt32());
        Assert.Equal(after, await VersionAsync(host));
        Assert.Contains(new StoredUnit("PV", "Unité PV", "Agence", "RES", 2), await StoredUnitsAsync(host));
    }

    [Fact]
    public async Task AMovedUnitsSubUnits_ArchivedOnesIncluded_FollowItInTheDatabase()
    {
        await using var host = await ApiHost.StartAsync(roles);
        const string tree = "code,name,type,parent_code\nDG,DG,Direction,\nRES,RES,Direction,DG\nAG,AG,Agence,RES\nOLD,OLD,Agence,RES\n";
        using (var created = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(tree, null, dryRun: false)))
        {
            Assert.True((await ReadJsonAsync(created)).GetProperty("saved").GetBoolean());
        }

        var old = Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT id FROM organization.org_units WHERE tenant_id = '{host.TenantId}' AND code = 'OLD'", reader => reader.GetGuid(0), Ct));
        using (var archived = await host.SendAsync(HttpMethod.Post, $"{Units}/{old}/archive", TestUser.Admin()))
        {
            Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        }

        var before = await VersionAsync(host);

        using var moved = await host.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), Form("code,name,type,parent_code\nSIEGE,Siège,Direction,\nRES,RES,Direction,SIEGE\n", null, dryRun: false));

        AssertJson("""{"created":1,"updated":1,"unchanged":0}""", WithoutHash((await ReadJsonAsync(moved)).GetProperty("units")));
        Assert.True(await VersionAsync(host) > before);
        Assert.Equal(
            [
                new StoredUnit("AG", "AG", "Agence", "RES", 3), new StoredUnit("DG", "DG", "Direction", null, 1),
                new StoredUnit("OLD", "OLD", "Agence", "RES", 3), new StoredUnit("RES", "RES", "Direction", "SIEGE", 2),
                new StoredUnit("SIEGE", "Siège", "Direction", null, 1),
            ],
            await StoredUnitsAsync(host));

        // Each path is its parent's and its own id, so the subtree of the new top unit is the whole moved branch.
        Assert.Equal(
            ["AG", "OLD", "RES", "SIEGE"],
            await PostgresFixture.QueryAsync(
                host.Database.Superuser,
                $"""
                SELECT unit.code FROM organization.org_units top
                JOIN organization.org_units unit ON unit.tenant_id = top.tenant_id AND unit.path <@ top.path
                WHERE top.tenant_id = '{host.TenantId}' AND top.code = 'SIEGE' ORDER BY unit.code
                """,
                reader => reader.GetString(0),
                Ct));
        Assert.Equal(
            0L,
            Assert.Single(await PostgresFixture.QueryAsync(
                host.Database.Superuser,
                $"""
                SELECT count(*) FROM organization.org_units unit LEFT JOIN organization.org_units parent ON parent.id = unit.parent_id
                WHERE unit.tenant_id = '{host.TenantId}'
                  AND unit.path <> coalesce(parent.path, ''::ltree) || text2ltree(replace(unit.id::text, '-', ''))
                """,
                reader => reader.GetInt64(0),
                Ct)));
    }

    private static JsonElement WithoutHash(JsonElement file) =>
        JsonSerializer.SerializeToElement(file.EnumerateObject().Where(member => member.Name != "sha256").ToDictionary(member => member.Name, member => member.Value));

    private static Task<long> VersionAsync(ApiHost host) => AskAsync(host, host.TenantId, queries => queries.GetAuthzVersionAsync(Ct));

    /// <summary>A form as the import wizard sends it: each file, the browser's time zone with a people file, and whether to save.</summary>
    internal static MultipartFormDataContent Form(
        string? units, string? positions, bool? dryRun = null, string? dryRunText = null, string? people = null, string? timeZone = null) =>
        Form(
            units is null ? null : Encoding.UTF8.GetBytes(units),
            positions is null ? null : Encoding.UTF8.GetBytes(positions),
            dryRun,
            dryRunText,
            people is null ? null : Encoding.UTF8.GetBytes(people),
            timeZone);

    // A form as the SPA's file inputs send it.
    private static MultipartFormDataContent Form(
        byte[]? units, byte[]? positions, bool? dryRun = null, string? dryRunText = null, byte[]? people = null, string? timeZone = null)
    {
        var form = new MultipartFormDataContent();
        if (units is not null)
        {
            form.Add(new ByteArrayContent(units), "units", "units.csv");
        }

        if (positions is not null)
        {
            form.Add(new ByteArrayContent(positions), "positions", "positions.csv");
        }

        if (people is not null)
        {
            form.Add(new ByteArrayContent(people), "people", "people.csv");
        }

        if (timeZone is not null)
        {
            form.Add(new StringContent(timeZone), "timeZone");
        }

        if ((dryRunText ?? (dryRun is { } value ? (value ? "true" : "false") : null)) is { } text)
        {
            form.Add(new StringContent(text), "dryRun");
        }

        return form;
    }

    private static string CultureInvariant(FormattableString text) => FormattableString.Invariant(text);

    internal static string Sha256(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    internal static void AssertJson(string expected, JsonElement actual)
    {
        using var wanted = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted.RootElement, actual), $"Expected {expected}, got {actual}.");
    }

    internal static void AssertData(string expected, AuditEntry entry)
    {
        using var stored = JsonDocument.Parse(entry.Data);
        AssertJson(expected, stored.RootElement);
    }

    // The tenant's units, read past row-level security, by code: each with its parent's code and its depth in the tree.
    private static async Task<List<StoredUnit>> StoredUnitsAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"""
            SELECT unit.code, unit.name, unit.type, parent.code, nlevel(unit.path)
            FROM organization.org_units unit LEFT JOIN organization.org_units parent ON parent.id = unit.parent_id
            WHERE unit.tenant_id = '{host.TenantId}' ORDER BY unit.code
            """,
            reader => new StoredUnit(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetInt32(4)),
            Ct);

    // The tenant's positions, by code: each with its unit's code, the code of the one it reports to, and whether it heads its unit.
    private static async Task<List<StoredPosition>> StoredPositionsAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"""
            SELECT position.code, position.title, unit.code, reports_to.code, unit.head_position_id IS NOT DISTINCT FROM position.id
            FROM organization.positions position
            JOIN organization.org_units unit ON unit.id = position.unit_id
            LEFT JOIN organization.positions reports_to ON reports_to.id = position.reports_to_id
            WHERE position.tenant_id = '{host.TenantId}' ORDER BY position.code
            """,
            reader => new StoredPosition(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetBoolean(4)),
            Ct);

    internal static async Task<long> ChartImportsAsync(ApiHost host) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT count(*) FROM organization.chart_imports WHERE tenant_id = '{host.TenantId}'",
            reader => reader.GetInt64(0),
            Ct));

    private sealed record StoredUnit(string Code, string Name, string Type, string? ParentCode, int Depth);

    private sealed record StoredPosition(string Code, string Title, string UnitCode, string? ReportsToCode, bool Head);
}
