using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// What the audit log records of the org units' writes (task B2, ADR-0014, ADR-0022): one entry per write that changes something,
/// by the administrator, about the unit under its name, with what it was before and after; nothing for a write that changes nothing or is refused.
/// The entries are real, so a shape the log refuses shows up here (ADR-0023).
/// </summary>
public sealed class OrgUnitFactsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Units = "/api/v1/organization/units";

    [Fact]
    public async Task EachWrite_AppendsItsEntry_WithTheValuesBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        OrgUnitId dg = default, drh = default;

        await host.TrackAsync(async () =>
        {
            dg = await SendAsync(host, admin, HttpMethod.Post, Units, new { code = "DG", name = "Direction générale", type = "Direction" });
            drh = await SendAsync(host, admin, HttpMethod.Post, Units, new { parentId = dg.Value, code = "DRH", name = "Ressources humaines", type = "Direction" });
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{drh}", new { code = "RH", name = "Capital humain", type = "Département" });
            await SendAsync(host, admin, HttpMethod.Post, $"{Units}/{drh}/move", new { parentId = (Guid?)null });
            await SendAsync(host, admin, HttpMethod.Post, $"{Units}/{drh}/archive", body: null);
        });

        // In the order the writes happened: each fact has its own message, so two facts a few milliseconds apart may be appended in either order.
        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).ToList();
        Assert.Equal(
            ["organization.unit.created", "organization.unit.created", "organization.unit.changed", "organization.unit.moved", "organization.unit.archived"],
            entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        Assert.Equal(
            [
                ("org_unit", dg.ToString(), "Direction générale"), ("org_unit", drh.ToString(), "Ressources humaines"),
                ("org_unit", drh.ToString(), "Capital humain"), ("org_unit", drh.ToString(), "Capital humain"), ("org_unit", drh.ToString(), "Capital humain"),
            ],
            entries.Select(entry => (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay)));
        AssertData("""{"parent":null,"code":"DG","name":"Direction générale","type":"Direction"}""", entries[0]);
        AssertData(
            $$"""{"parent":{"id":"{{dg}}","code":"DG","name":"Direction générale"},"code":"DRH","name":"Ressources humaines","type":"Direction"}""",
            entries[1]);
        AssertData(
            """
            {"before":{"code":"DRH","name":"Ressources humaines","type":"Direction"},"after":{"code":"RH","name":"Capital humain","type":"Département"}}
            """,
            entries[2]);
        AssertData($$"""{"before":{"id":"{{dg}}","code":"DG","name":"Direction générale"},"after":null}""", entries[3]);
        AssertData("""{"code":"RH","name":"Capital humain"}""", entries[4]);
    }

    [Fact]
    public async Task AWriteThatChangesNothing_OrIsRefused_AppendsNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        OrgUnitId hr = default, payroll = default;
        await host.TrackAsync(async () =>
        {
            hr = await SendAsync(host, admin, HttpMethod.Post, Units, new { code = "RH", name = "Capital humain", type = "Direction" });
            payroll = await SendAsync(host, admin, HttpMethod.Post, Units, new { parentId = hr.Value, code = "PAIE", name = "Paie", type = "Service" });
        });
        var before = (await host.AuditEntriesAsync()).Count;

        await host.TrackAsync(async () =>
        {
            // Nothing new: 200, and no fact.
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{payroll}", new { code = "PAIE", name = " Paie ", type = "Service" });
            await SendAsync(host, admin, HttpMethod.Post, $"{Units}/{payroll}/move", new { parentId = hr.Value });

            // Refused: nothing saved, so no fact.
            using var notEmpty = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/archive", admin);
            Assert.Equal(HttpStatusCode.Conflict, notEmpty.StatusCode);
            using var cycle = await host.SendAsync(HttpMethod.Post, $"{Units}/{hr}/move", admin, new { parentId = payroll.Value });
            Assert.Equal(HttpStatusCode.Conflict, cycle.StatusCode);
            using var forbidden = await host.SendAsync(HttpMethod.Put, $"{Units}/{payroll}", TestUser.Reader(), new { code = "X", name = "X", type = "X" });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        });

        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);
    }

    private static async Task<OrgUnitId> SendAsync(ApiHost host, TestUser user, HttpMethod method, string path, object? body)
    {
        using var response = await host.SendAsync(method, path, user, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
        return OrgUnitId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
    }

    private static void AssertData(string expected, AuditEntry entry)
    {
        using var stored = JsonDocument.Parse(entry.Data);
        using var wanted = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted.RootElement, stored.RootElement), $"{entry.Action}: expected {expected}, stored {entry.Data}.");
    }
}
