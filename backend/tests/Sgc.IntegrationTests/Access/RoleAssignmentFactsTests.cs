using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Organization.Contracts;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// What the audit log records of the role assignments' writes (task C4, ADR-0014, ADR-0022): one entry per write that changes something, by the
/// administrator, about the assignment under the role's and the principal's names, with the scope and the dates; nothing for a write that changes
/// nothing or is refused. The entries are real, so a shape the log refuses shows up here (ADR-0023).
/// </summary>
public sealed class RoleAssignmentFactsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    [Fact]
    public async Task EachWrite_AppendsItsEntry_WithTheScopeAndTheEndBeforeAndAfter()
    {
        await using var host = await ApiHost.StartAsync(roles);
        (RoleId Manager, OrgUnitId Branch, PositionId Director) setUp = default;
        await host.TrackAsync(async () =>
        {
            var branch = await UnitAsync(host, "PV");
            setUp = (await RoleAsync(host, "Responsable d'agence", "organization.structure.manage"), branch, await PositionAsync(host, branch, "DIR"));
        });
        var (manager, branch, director) = setUp;
        var before = (await host.AuditEntriesAsync()).Count;
        RoleAssignmentId assignment = default;

        await host.TrackAsync(async () =>
        {
            assignment = await GrantAsync(
                host, manager, "position", director.Value, branch, includeSubUnits: true, validFrom: "2025-03-01T08:00:00-05:00", validTo: "2030-01-01T00:00:00Z");
            await ChangeEndAsync(host, assignment, null);
            await RevokeAsync(host, assignment);
        });

        var entries = (await host.AuditEntriesAsync()).OrderBy(entry => entry.OccurredAt).Skip(before).ToList();
        Assert.Equal(
            ["access.role_assignment.granted", "access.role_assignment.changed", "access.role_assignment.revoked"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal(
            ("role_assignment", assignment.ToString(), "Responsable d'agence · Poste DIR"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay)));
        Assert.All(entries, entry => Assert.NotNull(entry.ActorUserId));
        var common = $$"""
            "role":{"id":"{{manager}}","name":"Responsable d'agence"},
            "principal":{"type":"position","id":"{{director}}","name":"Poste DIR","code":"DIR"},
            "unit":{"id":"{{branch}}","code":"PV","name":"Unité PV"},"includeSubUnits":true,"validFrom":"2025-03-01T13:00:00+00:00"
            """;
        AssertData("{" + common + ""","validTo":"2030-01-01T00:00:00+00:00"}""", entries[0]);
        AssertData("{" + common + ""","before":{"validTo":"2030-01-01T00:00:00+00:00"},"after":{"validTo":null}}""", entries[1]);
        using var revoked = JsonDocument.Parse(entries[2].Data);
        Assert.Equal(JsonValueKind.Null, revoked.RootElement.GetProperty("before").GetProperty("validTo").ValueKind);
        Assert.Equal(JsonValueKind.String, revoked.RootElement.GetProperty("after").GetProperty("validTo").ValueKind);
    }

    [Fact]
    public async Task AWriteThatChangesNothing_OrIsRefused_AppendsNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var marie = await UserAsync(host, "Marie Joseph");
        RoleAssignmentId maries = default;
        await host.TrackAsync(async () =>
        {
            maries = await GrantAsync(host, tenantAdmin, "user", marie.Value, validFrom: "2025-01-06T08:00:00-05:00");
            await AdminStopsCountingAsync(host); // Marie's is the last that counts
        });
        var before = await host.AuditEntriesAsync();

        await host.TrackAsync(async () =>
        {
            await ChangeEndAsync(host, maries, null); // its end already
            using var revoke = await host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{maries}/revoke", TestUser.Admin());
            using var onAUnit = await host.SendAsync(
                HttpMethod.Post, RoleAssignments, TestUser.Admin(),
                new { roleId = tenantAdmin.Value, principalType = "user", principalId = marie.Value, unitId = (await UnitAsync(host, "PV")).Value });
            Assert.Equal((409, 409), ((int)revoke.StatusCode, (int)onAUnit.StatusCode));
        });

        // The unit created on the way appends its own entry; no role assignment does.
        Assert.DoesNotContain(
            await host.AuditEntriesAsync(),
            entry => entry.Action.StartsWith("access.role_assignment.", StringComparison.Ordinal) && before.All(old => old.Id != entry.Id));
    }

    private static void AssertData(string expected, AuditEntry entry)
    {
        using var stored = JsonDocument.Parse(entry.Data);
        using var wanted = JsonDocument.Parse(expected);
        Assert.True(JsonElement.DeepEquals(wanted.RootElement, stored.RootElement), $"{entry.Action}: expected {expected}, stored {entry.Data}.");
    }
}
