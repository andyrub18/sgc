using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// What the audit log records of the assignments' writes (task B4, ADR-0014, ADR-0022): one entry per write that changes something, by the administrator,
/// about the assignment under the user's name and the position's title; nothing for a write that changes nothing or is refused.
/// Replacing a primary assignment records its end too. The entries are real, so a shape the log refuses shows up here (ADR-0023).
/// </summary>
public sealed class AssignmentFactsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    [Fact]
    public async Task StartingEndingAndReplacing_AppendTheirEntries_WithTheDatesBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        OrgUnitId branch = default;
        PositionId cashier = default, teller = default;
        UserId marie = default;
        await host.TrackAsync(async () =>
        {
            branch = await UnitAsync(host, "PV");
            cashier = await PositionAsync(host, branch, "CAI");
            teller = await PositionAsync(host, branch, "GUI");
        });
        marie = await UserAsync(host, "Marie Joseph");
        var before = (await host.AuditEntriesAsync()).Count;
        Guid acting = default, primary = default, replacement = default;

        await host.TrackAsync(async () =>
        {
            acting = await SendAsync(
                host, admin, HttpMethod.Post, $"{Positions}/{teller}/assignments",
                new { userId = marie.Value, kind = "acting", startsAt = "2026-12-01T08:00:00-05:00", endsAt = "2027-03-01T00:00:00-05:00" });
            await SendAsync(host, admin, HttpMethod.Post, $"{Assignments}/{acting}/end", new { endsAt = "2027-01-31T00:00:00-05:00" });
            primary = await SendAsync(host, admin, HttpMethod.Post, $"{Positions}/{cashier}/assignments", new { userId = marie.Value, kind = "primary", startsAt = "2025-01-06T08:00:00-05:00" });
            replacement = await SendAsync(
                host, admin, HttpMethod.Post, $"{Positions}/{teller}/assignments",
                new { userId = marie.Value, kind = "primary", startsAt = "2027-02-01T08:00:00-05:00", replacePrimary = true });
        });

        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).ThenBy(entry => entry.Action, StringComparer.Ordinal).Skip(before).ToList();
        Assert.Equal(
            [
                ("organization.assignment.started", acting), ("organization.assignment.ended", acting), ("organization.assignment.started", primary),
                ("organization.assignment.ended", primary), ("organization.assignment.started", replacement),
            ],
            entries.Select(entry => (entry.Action, Guid.Parse(entry.SubjectId!))));
        Assert.All(entries, entry => Assert.Equal((UserId?)host.AdminId, entry.ActorUserId));
        Assert.All(entries, entry => Assert.Equal("assignment", entry.SubjectType));
        Assert.Equal(
            ["Marie Joseph · Poste GUI", "Marie Joseph · Poste GUI", "Marie Joseph · Poste CAI", "Marie Joseph · Poste CAI", "Marie Joseph · Poste GUI"],
            entries.Select(entry => entry.SubjectDisplay));

        var pv = $$"""{"id":"{{branch}}","code":"PV","name":"Unité PV"}""";
        var gui = $$"""{"id":"{{teller}}","code":"GUI","title":"Poste GUI"}""";
        var cai = $$"""{"id":"{{cashier}}","code":"CAI","title":"Poste CAI"}""";
        var user = $$"""{"id":"{{marie}}","name":"Marie Joseph"}""";
        AssertData(
            $$$"""
            {"position":{{{gui}}},"unit":{{{pv}}},"user":{{{user}}},"kind":"acting",
             "startsAt":"2026-12-01T13:00:00+00:00","endsAt":"2027-03-01T05:00:00+00:00"}
            """,
            entries[0]);
        AssertData(
            $$$"""
            {"position":{{{gui}}},"unit":{{{pv}}},"user":{{{user}}},"kind":"acting","startsAt":"2026-12-01T13:00:00+00:00",
             "before":{"endsAt":"2027-03-01T05:00:00+00:00"},"after":{"endsAt":"2027-01-31T05:00:00+00:00"},"replacedBy":null}
            """,
            entries[1]);
        AssertData(
            $$$"""
            {"position":{{{cai}}},"unit":{{{pv}}},"user":{{{user}}},"kind":"primary",
             "startsAt":"2025-01-06T13:00:00+00:00","endsAt":null}
            """,
            entries[2]);
        AssertData(
            $$$"""
            {"position":{{{cai}}},"unit":{{{pv}}},"user":{{{user}}},"kind":"primary","startsAt":"2025-01-06T13:00:00+00:00",
             "before":{"endsAt":null},"after":{"endsAt":"2027-02-01T13:00:00+00:00"},"replacedBy":"{{{replacement}}}"}
            """,
            entries[3]);
        AssertData(
            $$$"""
            {"position":{{{gui}}},"unit":{{{pv}}},"user":{{{user}}},"kind":"primary",
             "startsAt":"2027-02-01T13:00:00+00:00","endsAt":null}
            """,
            entries[4]);
    }

    [Fact]
    public async Task AWriteThatChangesNothing_OrIsRefused_AppendsNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var admin = TestUser.Admin();
        PositionId cashier = default, teller = default;
        await host.TrackAsync(async () =>
        {
            var branch = await UnitAsync(host, "PV");
            cashier = await PositionAsync(host, branch, "CAI");
            teller = await PositionAsync(host, branch, "GUI");
        });
        var marie = await UserAsync(host, "Marie Joseph");
        AssignmentId acting = default;
        await host.TrackAsync(async () =>
        {
            await AssignAsync(host, cashier, marie);
            acting = await AssignAsync(host, teller, marie, kind: "acting", endsAt: "2030-01-01T00:00:00Z");
        });
        var before = (await host.AuditEntriesAsync()).Count;

        await host.TrackAsync(async () =>
        {
            // The end it already has: 200, and no fact.
            using var same = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{acting}/end", admin, new { endsAt = "2030-01-01T00:00:00Z" });
            Assert.Equal(HttpStatusCode.OK, same.StatusCode);

            // Refused: nothing saved, so no fact.
            using var primaryExists = await host.SendAsync(HttpMethod.Post, $"{Positions}/{teller}/assignments", admin, new { userId = marie.Value, kind = "primary" });
            Assert.Equal(HttpStatusCode.Conflict, primaryExists.StatusCode);
            using var later = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{acting}/end", admin, new { endsAt = "2031-01-01T00:00:00Z" });
            Assert.Equal(HttpStatusCode.Conflict, later.StatusCode);
            using var forbidden = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{acting}/end", TestUser.Reader());
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        });

        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);
    }

    // The id of the assignment that the write returns.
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
