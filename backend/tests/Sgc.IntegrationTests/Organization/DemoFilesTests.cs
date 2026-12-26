using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Identity.InvitationImportTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.ImportTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The demo bank's files in <c>deploy/demo/bank/</c> (Phase 1 task B8), imported as the exit demo's steps 2, 3 and 8 import them,
/// so that the files can't drift from the code: 12 units, 30 positions, 6 people, and a positions file with one bad line.
/// </summary>
public sealed class DemoFilesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Import = "/api/v1/organization/import";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheDemoFiles_ImportAsTheExitDemoImportsThem()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var (units, positions, invalid, people) = (Read("units.csv"), Read("positions.csv"), Read("positions-invalid.csv"), Read("people.csv"));

        // Step 2: one error, with its file, line and column, a position in an unknown unit; and nothing saved.
        using (var response = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units, invalid)))
        {
            var report = await ReadJsonAsync(response);
            AssertJson(
                """[{"file":"positions","line":23,"column":"unit_code","code":"organization.import.unknown_unit"}]""", report.GetProperty("errors"));
        }

        Assert.Equal(0L, await CountAsync(host, "organization.org_units"));

        // Step 3: 12 units and 30 positions to create, and no error. Confirmed, every position is vacant.
        using (var dryRun = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units, positions)))
        {
            AssertCounts("""{"units":{"created":12,"updated":0,"unchanged":0},"positions":{"created":30,"updated":0,"unchanged":0}}""", await ReadJsonAsync(dryRun));
        }

        using (var commit = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), Form(units, positions, dryRun: false)))
        {
            Assert.True((await ReadJsonAsync(commit)).GetProperty("saved").GetBoolean());
        }

        Assert.Equal((12L, 30L, 0L), (await CountAsync(host, "organization.org_units"), await CountAsync(host, "organization.positions"), await CountAsync(host, "organization.assignments")));

        // Steps 5 and 7 invite Marie Joseph and Jean Pierre by hand: they are users by step 8, and the people file names neither.
        await UserAsync(host, "Marie Joseph", email: "marie.joseph@demo.test");
        await UserAsync(host, "Jean Pierre", email: "jean.pierre@demo.test");

        // Step 8: 6 people to invite and 6 assignments.
        using (var dryRun = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(people, dryRun: true)))
        {
            AssertCounts("""{"people":{"created":6,"unchanged":0,"toInvite":6}}""", await ReadJsonAsync(dryRun));
        }

        // The wizard asks Identity's dry run too (D7), which counts the same 6 people, then invites them before it commits the file.
        AssertJson("""{"toInvite":6,"alreadyUsers":0,"invited":0,"errors":[]}""", await ImportAsync(host, people, dryRun: true));
        AssertJson("""{"toInvite":0,"alreadyUsers":0,"invited":6,"errors":[]}""", await ImportAsync(host, people, dryRun: false));
        Assert.Equal(6, host.IdentityProvider.SendCalls.Count);

        // Each is a user by now. A second commit changes nothing.
        using (var commit = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(people, dryRun: false)))
        {
            var report = await ReadJsonAsync(commit);
            Assert.True(report.GetProperty("saved").GetBoolean());
            AssertCounts("""{"people":{"created":6,"unchanged":0,"toInvite":0}}""", report);
        }

        using (var again = await host.SendAsync(HttpMethod.Post, Import, TestUser.Admin(), PeopleForm(people, dryRun: false)))
        {
            AssertCounts("""{"people":{"created":0,"unchanged":6,"toInvite":0}}""", await ReadJsonAsync(again));
        }

        Assert.Equal(6L, await CountAsync(host, "organization.assignments"));
    }

    // The demo files, where the repository keeps them.
    private static string Read(string name)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "deploy", "demo", "bank", name);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new InvalidOperationException($"deploy/demo/bank/{name} not found above {AppContext.BaseDirectory}.");
    }

    private static MultipartFormDataContent PeopleForm(string people, bool dryRun) =>
        Form(null, null, dryRun, people: people, timeZone: "America/Port-au-Prince");

    // The report's counts of each file the expected JSON names, without the hashes: no error, and nothing else is checked.
    private static void AssertCounts(string expected, JsonElement report)
    {
        Assert.Equal(0, report.GetProperty("errors").GetArrayLength());
        using var wanted = JsonDocument.Parse(expected);
        foreach (var file in wanted.RootElement.EnumerateObject())
        {
            var counts = report.GetProperty(file.Name).EnumerateObject().Where(member => member.Name != "sha256")
                .ToDictionary(member => member.Name, member => member.Value);
            AssertJson(file.Value.GetRawText(), JsonSerializer.SerializeToElement(counts));
        }
    }

    private static async Task<long> CountAsync(ApiHost host, string table) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT count(*) FROM {table} WHERE tenant_id = '{host.TenantId}'", reader => reader.GetInt64(0), Ct));
}
