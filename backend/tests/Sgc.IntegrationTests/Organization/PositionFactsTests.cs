using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// What the audit log records of the positions' writes and of the units' heads (task B3, ADR-0014, ADR-0022): one entry per write that changes something,
/// by the administrator, with what it was before and after; nothing for a write that changes nothing or is refused.
/// Archiving the head position, or moving it away, records the head's change too. The entries are real, so a shape the log refuses shows up here (ADR-0023).
/// </summary>
public sealed class PositionFactsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    [Fact]
    public async Task EachPositionWrite_AppendsItsEntry_WithTheValuesBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        OrgUnitId branch = default, otherBranch = default;
        await host.TrackAsync(async () =>
        {
            branch = await UnitAsync(host, "PV");
            otherBranch = await UnitAsync(host, "CAP");
        });
        var before = (await host.AuditEntriesAsync()).Count;
        PositionId director = default, cashier = default;

        await host.TrackAsync(async () =>
        {
            director = PositionId.From(await SendAsync(host, admin, HttpMethod.Post, Positions, new { unitId = branch.Value, code = "DIR", title = "Directeur" }));
            cashier = PositionId.From(
                await SendAsync(host, admin, HttpMethod.Post, Positions, new { unitId = branch.Value, code = "CAI", title = "Caissier", reportsToId = director.Value }));
            await SendAsync(host, admin, HttpMethod.Put, $"{Positions}/{cashier}", new { unitId = otherBranch.Value, code = "CAI-CAP", title = "Caissière", reportsToId = (Guid?)null });
            await SendAsync(host, admin, HttpMethod.Post, $"{Positions}/{cashier}/archive", body: null);
        });

        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).Skip(before).ToList();
        Assert.Equal(
            ["organization.position.created", "organization.position.created", "organization.position.changed", "organization.position.archived"],
            entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        Assert.Equal(
            [
                ("position", director.ToString(), "Directeur"), ("position", cashier.ToString(), "Caissier"),
                ("position", cashier.ToString(), "Caissière"), ("position", cashier.ToString(), "Caissière"),
            ],
            entries.Select(entry => (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay)));
        var pv = $$"""{"id":"{{branch}}","code":"PV","name":"Unité PV"}""";
        var cap = $$"""{"id":"{{otherBranch}}","code":"CAP","name":"Unité CAP"}""";
        AssertData($$"""{"unit":{{pv}},"code":"DIR","title":"Directeur","reportsTo":null}""", entries[0]);
        AssertData($$$"""{"unit":{{{pv}}},"code":"CAI","title":"Caissier","reportsTo":{"id":"{{{director}}}","code":"DIR","title":"Directeur"}}""", entries[1]);
        AssertData(
            $$$"""
            {"before":{"unit":{{{pv}}},"code":"CAI","title":"Caissier","reportsTo":{"id":"{{{director}}}","code":"DIR","title":"Directeur"}},
             "after":{"unit":{{{cap}}},"code":"CAI-CAP","title":"Caissière","reportsTo":null}}
            """,
            entries[2]);
        AssertData($$"""{"unit":{{cap}},"code":"CAI-CAP","title":"Caissière"}""", entries[3]);
    }

    [Fact]
    public async Task SettingReplacingAndClearingAHead_AndArchivingOrMovingTheHead_AppendHeadChanged_WithTheHeadBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        OrgUnitId branch = default, otherBranch = default;
        PositionId director = default, deputy = default;
        await host.TrackAsync(async () =>
        {
            branch = await UnitAsync(host, "PV");
            otherBranch = await UnitAsync(host, "CAP");
            director = await PositionAsync(host, branch, "DIR");
            deputy = await PositionAsync(host, branch, "ADJ");
        });
        var before = (await host.AuditEntriesAsync()).Count;

        await host.TrackAsync(async () =>
        {
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = deputy.Value });
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = (Guid?)null });
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
            await SendAsync(host, admin, HttpMethod.Post, $"{Positions}/{director}/archive", body: null);
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = deputy.Value });
            await SendAsync(host, admin, HttpMethod.Put, $"{Positions}/{deputy}", new { unitId = otherBranch.Value, code = "ADJ", title = "Poste ADJ", reportsToId = (Guid?)null });
        });

        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).Skip(before).ToList();
        var heads = entries.Where(entry => entry.Action == "organization.unit.head_changed").ToList();
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        Assert.All(heads, entry => Assert.Equal(("org_unit", branch.ToString(), "Unité PV"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay)));
        Assert.Equal(7, heads.Count);
        var dir = $$"""{"id":"{{director}}","code":"DIR","title":"Poste DIR"}""";
        var adj = $$"""{"id":"{{deputy}}","code":"ADJ","title":"Poste ADJ"}""";
        AssertData($$"""{"before":null,"after":{{dir}}}""", heads[0]);
        AssertData($$"""{"before":{{dir}},"after":{{adj}}}""", heads[1]);
        AssertData($$"""{"before":{{adj}},"after":null}""", heads[2]);
        AssertData($$"""{"before":null,"after":{{dir}}}""", heads[3]);
        AssertData($$"""{"before":{{dir}},"after":null}""", heads[4]);
        AssertData($$"""{"before":null,"after":{{adj}}}""", heads[5]);
        AssertData($$"""{"before":{{adj}},"after":null}""", heads[6]);

        // Archiving and moving the head record the position's own fact too.
        Assert.Equal(
            ["organization.position.archived", "organization.position.changed"],
            entries.Select(entry => entry.Action).Where(action => action.StartsWith("organization.position.", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AWriteThatChangesNothing_OrIsRefused_AppendsNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        OrgUnitId branch = default, otherBranch = default;
        PositionId director = default, cashier = default, elsewhere = default;
        await host.TrackAsync(async () =>
        {
            branch = await UnitAsync(host, "PV");
            otherBranch = await UnitAsync(host, "CAP");
            director = await PositionAsync(host, branch, "DIR");
            cashier = await PositionAsync(host, branch, "CAI", reportsTo: director);
            elsewhere = await PositionAsync(host, otherBranch, "DIR-CAP");
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
        });
        var before = (await host.AuditEntriesAsync()).Count;

        await host.TrackAsync(async () =>
        {
            // Nothing new: 200, and no fact.
            await SendAsync(host, admin, HttpMethod.Put, $"{Positions}/{cashier}", new { unitId = branch.Value, code = "CAI", title = " Poste CAI ", reportsToId = director.Value });
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{branch}/head", new { positionId = director.Value });
            await SendAsync(host, admin, HttpMethod.Put, $"{Units}/{otherBranch}/head", new { positionId = (Guid?)null });

            // Refused: nothing saved, so no fact.
            using var hasReports = await host.SendAsync(HttpMethod.Post, $"{Positions}/{director}/archive", admin);
            Assert.Equal(HttpStatusCode.Conflict, hasReports.StatusCode);
            using var cycle = await host.SendAsync(
                HttpMethod.Put, $"{Positions}/{director}", admin, new { unitId = branch.Value, code = "DIR", title = "Poste DIR", reportsToId = cashier.Value });
            Assert.Equal(HttpStatusCode.Conflict, cycle.StatusCode);
            using var outside = await host.SendAsync(HttpMethod.Put, $"{Units}/{branch}/head", admin, new { positionId = elsewhere.Value });
            Assert.Equal(HttpStatusCode.Conflict, outside.StatusCode);
            using var forbidden = await host.SendAsync(HttpMethod.Post, Positions, TestUser.Reader(), new { unitId = branch.Value, code = "X", title = "X" });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        });

        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);
    }

    // The id of the position or the unit that the write returns.
    private static async Task<Guid> SendAsync(ApiHost host, TestUser user, HttpMethod method, string path, object? body)
    {
        using var response = await host.SendAsync(method, path, user, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static void AssertData(string expected, AuditEntry entry)
    {
        using var stored = JsonDocument.Parse(entry.Data);
        using var wanted = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted.RootElement, stored.RootElement), $"{entry.Action}: expected {expected}, stored {entry.Data}.");
    }
}
