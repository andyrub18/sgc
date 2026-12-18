using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.ImportTests;
using static Sgc.IntegrationTests.Organization.OrganizationQueriesTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The people file of the org chart's import (task B8): <c>POST /api/v1/organization/import</c> takes <c>people</c> and the browser's
/// <c>timeZone</c>. Each line gives a user a position under B4's rules, from a day that starts at midnight in that zone. A dry run counts
/// the addresses no user has as people to invite; a commit needs them to be users, and raises the facts of assignments made by hand.
/// </summary>
public sealed class ImportPeopleTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Import = "/api/v1/organization/import";

    private const string Haiti = "America/Port-au-Prince";

    private const string UnitsCsv = "code,name,type,parent_code\nAG-PV,Agence de Pétion-Ville,Agence,\n";

    private const string PositionsCsv =
        "code,title,unit_code,reports_to_code,unit_head\nDIR-PV,Directrice d'agence,AG-PV,,oui\nCAI-PV,Caissier,AG-PV,DIR-PV,\nSC-PV,Chargée de clientèle,AG-PV,DIR-PV,\n";

    // The Identity module's columns that Organization ignores come first, as in the template.
    private const string PeopleCsv =
        "email,first_name,last_name,language,position_code,kind,start_date\n"
        + "rose.celestin@demo.test,Rose,Célestin,ht,DIR-PV,primary,2027-01-04\n"
        + "Paul.Denis@demo.test,Paul,Denis,fr,CAI-PV,intérim,2026-07-01\n"
        + "paul.denis@demo.test,Paul,Denis,fr,SC-PV,,\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OneCommit_CreatesUnitsPositionsAndAssignments_StartingAtMidnightInTheBrowsersZone_AndTheAuditLogRecordsEach()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var rose = await UserAsync(host, "Rose Célestin", email: "rose.celestin@demo.test");
        var paul = await UserAsync(host, "Paul Denis", email: "paul.denis@demo.test");
        var admin = TestUser.Admin();
        var before = await AskAsync(host, host.TenantId, queries => queries.GetAuthzVersionAsync(Ct));

        await host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(
                HttpMethod.Post, Import, admin, Form(UnitsCsv, PositionsCsv, dryRun: false, people: PeopleCsv, timeZone: Haiti));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertJson(
                $$"""
                {"saved":true,
                 "units":{"sha256":"{{Sha256(UnitsCsv)}}","created":1,"updated":0,"unchanged":0},
                 "positions":{"sha256":"{{Sha256(PositionsCsv)}}","created":3,"updated":0,"unchanged":0},
                 "people":{"sha256":"{{Sha256(PeopleCsv)}}","created":3,"unchanged":0,"toInvite":0},
                 "errors":[]}
                """,
                await ReadJsonAsync(response));
        });

        // A winter day starts at 05:00 UTC in Port-au-Prince, a summer day at 04:00; a line without a date starts when the import runs.
        var stored = await StoredAssignmentsAsync(host);
        Assert.Equal(
            [
                new StoredAssignment("CAI-PV", paul.Value, "Acting", new DateTimeOffset(2026, 7, 1, 4, 0, 0, TimeSpan.Zero)),
                new StoredAssignment("DIR-PV", rose.Value, "Primary", new DateTimeOffset(2027, 1, 4, 5, 0, 0, TimeSpan.Zero)),
            ],
            stored.Take(2));
        Assert.Equal(("SC-PV", paul.Value, "Primary"), (stored[2].PositionCode, stored[2].UserId, stored[2].Kind));
        var now = TimeProvider.System.GetUtcNow();
        Assert.InRange(stored[2].StartsAt, now.AddMinutes(-5), now);
        Assert.True(await AskAsync(host, host.TenantId, queries => queries.GetAuthzVersionAsync(Ct)) > before);

        // The users' own first sign-ins aside, the administrator did it all.
        var entries = (await host.AuditEntriesAsync()).Where(entry => entry.Action.StartsWith("organization.", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, entries.Count(entry => entry.Action == "organization.assignment.started"));
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        AssertData(
            $$"""
            {"units":{"sha256":"{{Sha256(UnitsCsv)}}","created":1,"updated":0,"unchanged":0},
             "positions":{"sha256":"{{Sha256(PositionsCsv)}}","created":3,"updated":0,"unchanged":0},
             "people":{"sha256":"{{Sha256(PeopleCsv)}}","created":3,"updated":0,"unchanged":0} }
            """,
            Assert.Single(entries, entry => entry.Action == "organization.chart.imported"));
    }

    [Fact]
    public async Task ThePeopleFileTwice_TheSecondImportChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ImportStructureAsync(host);
        await UserAsync(host, "Rose Célestin", email: "rose.celestin@demo.test");
        await UserAsync(host, "Paul Denis", email: "paul.denis@demo.test");

        await host.TrackAsync(async () =>
        {
            using var first = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(PeopleCsv, dryRun: false));
            Assert.True((await ReadJsonAsync(first)).GetProperty("saved").GetBoolean());
        });
        var afterFirst = await StoredAssignmentsAsync(host);
        var version = await AskAsync(host, host.TenantId, queries => queries.GetAuthzVersionAsync(Ct));
        var startedFacts = (await host.AuditEntriesAsync()).Count(entry => entry.Action == "organization.assignment.started");

        await host.TrackAsync(async () =>
        {
            using var second = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(PeopleCsv, dryRun: false));
            AssertJson(
                $$"""
                {"saved":true,"units":null,"positions":null,
                 "people":{"sha256":"{{Sha256(PeopleCsv)}}","created":0,"unchanged":3,"toInvite":0},
                 "errors":[]}
                """,
                await ReadJsonAsync(second));
        });

        Assert.Equal(afterFirst, await StoredAssignmentsAsync(host));
        Assert.Equal(version, await AskAsync(host, host.TenantId, queries => queries.GetAuthzVersionAsync(Ct)));
        var entries = await host.AuditEntriesAsync();
        Assert.Equal(startedFacts, entries.Count(entry => entry.Action == "organization.assignment.started"));
        Assert.Equal(3, entries.Count(entry => entry.Action == "organization.chart.imported")); // the structure's, then the people file's twice
    }

    [Fact]
    public async Task ADryRun_CountsTheAddressesNoUserHasAsPeopleToInvite_AndACommitReportsThemAndSavesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ImportStructureAsync(host);
        await UserAsync(host, "Rose Célestin", email: "Rose.Celestin@Demo.test");

        using var dryRun = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(PeopleCsv, dryRun: null));
        using var commit = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(PeopleCsv, dryRun: false));

        AssertJson(
            $$"""
            {"saved":false,"units":null,"positions":null,
             "people":{"sha256":"{{Sha256(PeopleCsv)}}","created":3,"unchanged":0,"toInvite":1},
             "errors":[]}
            """,
            await ReadJsonAsync(dryRun));
        AssertJson(
            """
            [{"file":"people","line":3,"column":"email","code":"organization.import.user_not_found"},
             {"file":"people","line":4,"column":"email","code":"organization.import.user_not_found"}]
            """,
            (await ReadJsonAsync(commit)).GetProperty("errors"));
        Assert.Empty(await StoredAssignmentsAsync(host));
    }

    [Fact]
    public async Task ASecondPrimaryInTheFile_IsReportedWithItsLine_AndNothingIsSaved()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ImportStructureAsync(host);
        await UserAsync(host, "Rose Célestin", email: "rose.celestin@demo.test");
        const string people = "email,position_code,kind,start_date\nrose.celestin@demo.test,DIR-PV,primary,\nrose.celestin@demo.test,CAI-PV,prensipal,\n";

        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(people, dryRun: false));

        var report = await ReadJsonAsync(response);
        Assert.False(report.GetProperty("saved").GetBoolean());
        AssertJson("""[{"file":"people","line":3,"column":"kind","code":"organization.assignment.primary_exists"}]""", report.GetProperty("errors"));
        Assert.Empty(await StoredAssignmentsAsync(host));
        Assert.Equal(1, await ChartImportsAsync(host)); // the structure's import alone
    }

    [Fact]
    public async Task APrimaryWhileTheUserHasOneElsewhere_AndADeactivatedUser_AreErrors_ButALineThatChangesNothingIsnt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ImportStructureAsync(host);
        var rose = await UserAsync(host, "Rose Célestin", email: "rose.celestin@demo.test");
        await UserAsync(host, "Paul Denis", deactivated: true, email: "paul.denis@demo.test");
        await AssignAsync(host, await PositionIdAsync(host, "DIR-PV"), rose);
        const string people =
            "email,position_code,kind,start_date\nrose.celestin@demo.test,DIR-PV,acting,2020-01-01\nrose.celestin@demo.test,CAI-PV,,\npaul.denis@demo.test,SC-PV,,\n";

        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(people, dryRun: true));

        var report = await ReadJsonAsync(response);
        AssertJson("""{"created":0,"unchanged":1,"toInvite":0}""", WithoutHash(report.GetProperty("people")));
        AssertJson(
            """
            [{"file":"people","line":3,"column":"kind","code":"organization.assignment.primary_exists"},
             {"file":"people","line":4,"column":"email","code":"organization.assignment.user_deactivated"}]
            """,
            report.GetProperty("errors"));
    }

    [Fact]
    public async Task WithAPeopleFile_ATimeZoneIsRequired_AndAKnownOne_400_AndAReaderGets403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var overFile = new string('a', (2 * 1024 * 1024) + 1);

        using var noZone = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun: true, people: PeopleCsv));
        using var unknownZone = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun: true, people: PeopleCsv, timeZone: "Mars/Olympus"));
        using var pathZone = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun: true, people: PeopleCsv, timeZone: "../../etc/passwd"));
        using var tooLarge = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(null, null, dryRun: true, people: overFile, timeZone: Haiti));
        using var reader = await host.SendAsync(HttpMethod.Post, Import, TestUser.Reader(), PeopleForm(PeopleCsv, dryRun: true));

        AssertJson("""{"timeZone":["validation.required"]}""", (await ReadProblemAsync(noZone, 400)).GetProperty("errors"));
        AssertJson("""{"timeZone":["validation.format"]}""", (await ReadProblemAsync(unknownZone, 400)).GetProperty("errors"));
        AssertJson("""{"timeZone":["validation.format"]}""", (await ReadProblemAsync(pathZone, 400)).GetProperty("errors"));
        AssertJson("""{"people":["organization.import.file_too_large"]}""", (await ReadProblemAsync(tooLarge, 400)).GetProperty("errors"));
        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(reader, 403)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AFileWithoutAColumnOrganizationReads_IsReportedAlone_AndTheOthersArentNeeded()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await ImportStructureAsync(host);
        await UserAsync(host, "Rose Célestin", email: "rose.celestin@demo.test");

        using var missing = await host.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), PeopleForm("email,first_name,position_code,kind\nrose.celestin@demo.test,Rose,DIR-PV,\n", dryRun: true));
        using var onlyItsOwn = await host.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), PeopleForm("email,position_code,kind,start_date\nrose.celestin@demo.test,DIR-PV,,\n", dryRun: true));

        AssertJson("""[{"file":"people","line":1,"column":"start_date","code":"csv.missing_column"}]""", (await ReadJsonAsync(missing)).GetProperty("errors"));
        AssertJson("""{"created":1,"unchanged":0,"toInvite":0}""", WithoutHash((await ReadJsonAsync(onlyItsOwn)).GetProperty("people")));
    }

    [Fact]
    public async Task AnotherTenantsUsersAndPositions_AreUnknown()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        await ImportStructureAsync(demo);
        await UserAsync(acme, "Rose Célestin", email: "rose.celestin@demo.test");
        await UserAsync(demo, "Paul Denis", email: "paul.denis@demo.test");

        // Rose is acme's: to demo, an address to invite. Acme has no position DIR-PV.
        using var demoDryRun = await demo.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), PeopleForm("email,position_code,kind,start_date\nrose.celestin@demo.test,DIR-PV,,\n", dryRun: true));
        using var demoCommit = await demo.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), PeopleForm("email,position_code,kind,start_date\nrose.celestin@demo.test,DIR-PV,,\n", dryRun: false));
        using var acmeCommit = await acme.SendAsync(
            HttpMethod.Post, Import, TestUser.Admin(), PeopleForm("email,position_code,kind,start_date\nrose.celestin@demo.test,DIR-PV,,\n", dryRun: false));

        AssertJson("""{"created":1,"unchanged":0,"toInvite":1}""", WithoutHash((await ReadJsonAsync(demoDryRun)).GetProperty("people")));
        AssertJson(
            """[{"file":"people","line":2,"column":"email","code":"organization.import.user_not_found"}]""",
            (await ReadJsonAsync(demoCommit)).GetProperty("errors"));
        AssertJson(
            """[{"file":"people","line":2,"column":"position_code","code":"organization.import.unknown_position"}]""",
            (await ReadJsonAsync(acmeCommit)).GetProperty("errors"));
        Assert.Empty(await StoredAssignmentsAsync(demo));
        Assert.Empty(await StoredAssignmentsAsync(acme));
    }

    private static async Task ImportStructureAsync(ApiHost host)
    {
        using var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(UnitsCsv, PositionsCsv, dryRun: false));
        Assert.True((await ReadJsonAsync(response)).GetProperty("saved").GetBoolean());
    }

    private static MultipartFormDataContent PeopleForm(string people, bool? dryRun) => Form(null, null, dryRun, people: people, timeZone: Haiti);

    private static JsonElement WithoutHash(JsonElement file) =>
        JsonSerializer.SerializeToElement(
            file.EnumerateObject().Where(member => member.Name != "sha256").ToDictionary(member => member.Name, member => member.Value));

    private static async Task<PositionId> PositionIdAsync(ApiHost host, string code) =>
        PositionId.From(Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT id FROM organization.positions WHERE tenant_id = '{host.TenantId}' AND code = '{code}'",
            reader => reader.GetGuid(0),
            Ct)));

    // The tenant's assignments, read past row-level security, by position code then start: none of them ends.
    private static async Task<List<StoredAssignment>> StoredAssignmentsAsync(ApiHost host)
    {
        var stored = await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"""
            SELECT position.code, assignment.user_id, assignment.kind, assignment.starts_at, assignment.ends_at IS NULL
            FROM organization.assignments assignment JOIN organization.positions position ON position.id = assignment.position_id
            WHERE assignment.tenant_id = '{host.TenantId}' ORDER BY position.code, assignment.starts_at
            """,
            reader => (Assignment: new StoredAssignment(reader.GetString(0), reader.GetGuid(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3)), Open: reader.GetBoolean(4)),
            Ct);
        Assert.All(stored, row => Assert.True(row.Open));
        return [.. stored.Select(row => row.Assignment)];
    }

    private sealed record StoredAssignment(string PositionCode, Guid UserId, string Kind, DateTimeOffset StartsAt);
}
