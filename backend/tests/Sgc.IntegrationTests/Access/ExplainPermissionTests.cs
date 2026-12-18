using System.Globalization;
using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// "Why can Jean do this?" (Phase 1 task C8): <c>GET /api/v1/access/explain</c>, with <c>access.roles.read</c> (Tenant Admin's: <c>TestUser.Admin()</c>),
/// lists the role assignments in force whose role holds a permission, made to the user or to a position they hold, each with whether it gives
/// the permission where the question asks and why not. That its answer is the resolver's is <c>EffectiveAssignmentsTests</c>' (Explain).
/// </summary>
public sealed class ExplainPermissionTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Explain = "/api/v1/access/explain";

    private const string Structure = "organization.structure.manage";

    private const string AuditRead = "audit.read";

    private const string Past = "2025-01-06T08:00:00-05:00";

    private static readonly IFormatProvider _invariant = CultureInfo.InvariantCulture;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARoleAssignedToAUser_OnABranchAndItsSubUnits_GivesAnOrgUnitPermissionThere_ButNotOnASibling()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var team = await SubUnitAsync(host, branch, "CAI", "Caisse");
        var sibling = await SubUnitAsync(host, bank, "CAP", "Agence du Cap-Haïtien");
        var marie = await UserAsync(host, "Marie Joseph");
        var grant = await GrantAsync(host, await RoleAsync(host, "Gestion", Structure), "user", marie.Value, branch, includeSubUnits: true, validFrom: Past);

        var onTheTeam = await ExplainAsync(host, marie, Structure, team);
        var onTheSibling = await ExplainAsync(host, marie, Structure, sibling);
        var anywhere = await ExplainAsync(host, marie, Structure, unit: null);

        Assert.Equal((Structure, "orgUnit", "CAI", true, "roleAssignments"), Summary(onTheTeam));
        var gives = Assert.Single(Items(onTheTeam));
        Assert.Equal((grant.Value, "Gestion", "user", "Marie Joseph", "PV", true), Assignment(gives));
        Assert.Equal((true, (string?)null), Verdict(gives));
        Assert.Equal(JsonValueKind.Null, gives.GetProperty("positionAssignment").ValueKind);
        Assert.Equal(DateTimeOffset.Parse(Past, _invariant), gives.GetProperty("givesFrom").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, gives.GetProperty("givesTo").ValueKind);

        Assert.Equal((Structure, "orgUnit", "CAP", false, "roleAssignments"), Summary(onTheSibling));
        Assert.Equal((false, "outsideScope"), Verdict(Assert.Single(Items(onTheSibling))));

        // Without a unit, the endpoint's question: any scope gives it.
        Assert.Equal((Structure, "orgUnit", null, true, "roleAssignments"), Summary(anywhere));
    }

    [Fact]
    public async Task ARoleAssignedToAPosition_IsExplainedThroughTheUsersAssignment_FromTheLaterOfTheTwoStarts()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var director = await PositionAsync(host, branch, "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        var acting = await AssignAsync(host, director, marie, kind: "acting", startsAt: "2025-06-01T00:00:00Z");
        var grant = await GrantAsync(host, await RoleAsync(host, "Direction", Structure), "position", director.Value, branch, includeSubUnits: true, validFrom: Past);

        var explanation = await ExplainAsync(host, marie, Structure, branch);

        Assert.Equal((Structure, "orgUnit", "PV", true, "roleAssignments"), Summary(explanation));
        var through = Assert.Single(Items(explanation));
        Assert.Equal((grant.Value, "Direction", "position", "Poste DIR", "PV", true), Assignment(through));
        Assert.Equal("DIR", through.GetProperty("roleAssignment").GetProperty("principal").GetProperty("code").GetString());
        var holding = through.GetProperty("positionAssignment");
        Assert.Equal(
            (acting.Value, "acting", "PV", DateTimeOffset.Parse("2025-06-01T00:00:00Z", _invariant)),
            (holding.GetProperty("id").GetGuid(), holding.GetProperty("kind").GetString(), holding.GetProperty("positionUnit").GetProperty("code").GetString(),
                holding.GetProperty("startsAt").GetDateTimeOffset()));
        Assert.Equal(DateTimeOffset.Parse("2025-06-01T00:00:00Z", _invariant), through.GetProperty("givesFrom").GetDateTimeOffset());
        Assert.Equal((true, (string?)null), Verdict(through));
    }

    [Fact]
    public async Task ATenantPermission_InARoleOnAUnit_GivesNothingThere_AndTheUnitAskedAbout_IsIgnored()
    {
        // ADR-0028: a role assigned on an org unit gives less than its list shows, and the explainer says it.
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var marie = await UserAsync(host, "Marie Joseph");
        var auditor = await RoleAsync(host, "Audit", AuditRead);
        var onTheBranch = await GrantAsync(host, auditor, "user", marie.Value, branch, includeSubUnits: true, validFrom: Past);

        var before = await ExplainAsync(host, marie, AuditRead, branch);
        var atTenantScope = await GrantAsync(host, auditor, "user", marie.Value, validFrom: Past);
        var after = await ExplainAsync(host, marie, AuditRead, OrgUnitId.New()); // a unit the tenant doesn't have: not even looked up

        Assert.Equal((AuditRead, "tenant", null, false, "roleAssignments"), Summary(before));
        var refused = Assert.Single(Items(before));
        Assert.Equal((false, "tenantScopeRequired"), Verdict(refused));
        Assert.Equal([AuditRead], refused.GetProperty("roleAssignment").GetProperty("ineffectivePermissions").EnumerateArray().Select(name => name.GetString()));

        // The one that gives it first.
        Assert.Equal((AuditRead, "tenant", null, true, "roleAssignments"), Summary(after));
        Assert.Equal(
            [(atTenantScope.Value, true, null), (onTheBranch.Value, false, "tenantScopeRequired")],
            Items(after).Select(item => (item.GetProperty("roleAssignment").GetProperty("id").GetGuid(), Verdict(item).Gives, Verdict(item).Reason)));
    }

    [Fact]
    public async Task AnEveryUserPermission_IsEveryActiveUsers_WithNoRole_AndTenantAdmin_GivesEveryOther()
    {
        await using var host = await ApiHost.StartAsync(roles);

        var everyUser = await ExplainAsync(host, host.ReaderId, "organization.read", unit: null);
        var admin = await ExplainAsync(host, host.AdminId, "audit.verify", unit: null);

        Assert.Equal(("organization.read", "everyUser", null, true, "everyUser"), Summary(everyUser));
        Assert.Empty(Items(everyUser));
        Assert.Equal(("audit.verify", "tenant", null, true, "roleAssignments"), Summary(admin));
        var tenantAdmin = Assert.Single(Items(admin));
        Assert.Equal((await TenantAdminAsync(host)).Value, tenantAdmin.GetProperty("roleAssignment").GetProperty("role").GetProperty("id").GetGuid());
        Assert.Equal((true, (string?)null), Verdict(tenantAdmin));
    }

    [Fact]
    public async Task ADeactivatedUser_HoldsNothing_AndTheRoleAssignmentsThatWouldGiveIt_AreListed_GivingNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await SubUnitAsync(host, await UnitAsync(host, "BNK"), "PV", "Agence de Pétion-Ville");
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await RoleAsync(host, "Gestion", Structure), "user", marie.Value, validFrom: Past);
        var auditor = await RoleAsync(host, "Audit", AuditRead);
        var atTenantScope = await GrantAsync(host, auditor, "user", marie.Value, validFrom: Past);
        var onTheBranch = await GrantAsync(host, auditor, "user", marie.Value, branch, includeSubUnits: true, validFrom: Past);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{marie}'", Ct);

        var structure = await ExplainAsync(host, marie, Structure, unit: null);
        var audit = await ExplainAsync(host, marie, AuditRead, unit: null);
        var everyUser = await ExplainAsync(host, marie, "organization.read", unit: null);

        Assert.Equal((Structure, "orgUnit", null, false, "deactivated"), Summary(structure));
        Assert.Equal((false, "userDeactivated"), Verdict(Assert.Single(Items(structure))));

        // One that wouldn't give it anyway keeps its own reason.
        Assert.Equal((AuditRead, "tenant", null, false, "deactivated"), Summary(audit));
        Assert.Equal(
            [(atTenantScope.Value, (false, "userDeactivated")), (onTheBranch.Value, (false, "tenantScopeRequired"))],
            Items(audit)
                .Select(item => (item.GetProperty("roleAssignment").GetProperty("id").GetGuid(), Verdict(item)))
                .OrderBy(item => item.Item1 == atTenantScope.Value ? 0 : 1));

        Assert.Equal(("organization.read", "everyUser", null, false, "deactivated"), Summary(everyUser));
        Assert.Empty(Items(everyUser));
    }

    [Fact]
    public async Task AnAssignmentThatEnded_OrHasntStarted_OrWhoseRoleLacksThePermission_IsntListed()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var revoked = await GrantAsync(host, await RoleAsync(host, "Ancienne", Structure), "user", marie.Value, validFrom: Past);
        await RevokeAsync(host, revoked);
        await GrantAsync(host, await RoleAsync(host, "Future", Structure), "user", marie.Value, validFrom: "2030-01-01T00:00:00Z");
        await GrantAsync(host, await RoleAsync(host, "Autre", "organization.assignments.manage"), "user", marie.Value, validFrom: Past);

        var explanation = await ExplainAsync(host, marie, Structure, unit: null);

        Assert.Equal((Structure, "orgUnit", null, false, "roleAssignments"), Summary(explanation));
        Assert.Empty(Items(explanation));
    }

    [Fact]
    public async Task WithoutAccessRolesRead_ItGets403WithItsCode()
    {
        // access.roles.read has Tenant reach: a user without a role holds it nowhere.
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, Url(host.AdminId, Structure, unit: null), TestUser.Reader());
        using var anonymous = await host.SendAsync(HttpMethod.Get, Url(host.AdminId, Structure, unit: null), user: null);

        Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnotherTenantsUser_OrUnit_IsNotFound()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var acmeUser = await UserAsync(acme, "Rose Célestin");
        var acmeUnit = await UnitAsync(acme, "ACM");

        using var user = await demo.SendAsync(HttpMethod.Get, Url(acmeUser, Structure, unit: null), TestUser.Admin());
        using var unknownUser = await demo.SendAsync(HttpMethod.Get, Url(UserId.New(), Structure, unit: null), TestUser.Admin());
        using var unit = await demo.SendAsync(HttpMethod.Get, Url(demo.AdminId, Structure, acmeUnit), TestUser.Admin());

        Assert.Equal("access.role_assignment.user_not_found", (await ReadProblemAsync(user, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.user_not_found", (await ReadProblemAsync(unknownUser, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.unit_not_found", (await ReadProblemAsync(unit, 404)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnInvalidRequest_Gets400_WithAFieldCodeEach()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var missing = await host.SendAsync(HttpMethod.Get, Explain, TestUser.Admin());
        using var unknown = await host.SendAsync(HttpMethod.Get, Url(host.AdminId, "documents.publish", unit: null), TestUser.Admin());
        using var badId = await host.SendAsync(HttpMethod.Get, $"{Explain}?userId=not-an-id&permission={Structure}", TestUser.Admin());

        Assert.Equal([("permission", "validation.required"), ("userId", "validation.required")], FieldCodes(await ReadProblemAsync(missing, 400)));
        Assert.Equal([("permission", "access.role.permission_unknown")], FieldCodes(await ReadProblemAsync(unknown, 400)));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
    }

    private static string Url(UserId user, string permission, OrgUnitId? unit) =>
        $"{Explain}?userId={user}&permission={Uri.EscapeDataString(permission)}" + (unit is { } id ? $"&unitId={id}" : "");

    private static async Task<JsonElement> ExplainAsync(ApiHost host, UserId user, string permission, OrgUnitId? unit)
    {
        using var response = await host.SendAsync(HttpMethod.Get, Url(user, permission, unit), TestUser.Admin());
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await ReadJsonAsync(response);
    }

    // The permission, its reach, the unit's code, whether it's held, and the basis.
    private static (string? Permission, string? Reach, string? UnitCode, bool Held, string? Basis) Summary(JsonElement explanation) =>
    (
        explanation.GetProperty("permission").GetString(),
        explanation.GetProperty("reach").GetString(),
        explanation.GetProperty("unit") is { ValueKind: JsonValueKind.Object } unit ? unit.GetProperty("code").GetString() : null,
        explanation.GetProperty("held").GetBoolean(),
        explanation.GetProperty("basis").GetString()
    );

    private static List<JsonElement> Items(JsonElement explanation) => [.. explanation.GetProperty("roleAssignments").EnumerateArray()];

    // The role assignment's id, its role's name, its principal's type and name, its unit's code, and whether it includes the sub-units.
    private static (Guid Id, string? Role, string? PrincipalType, string? Principal, string? UnitCode, bool IncludeSubUnits) Assignment(JsonElement item)
    {
        var assignment = item.GetProperty("roleAssignment");
        return (
            assignment.GetProperty("id").GetGuid(),
            assignment.GetProperty("role").GetProperty("name").GetString(),
            assignment.GetProperty("principal").GetProperty("type").GetString(),
            assignment.GetProperty("principal").GetProperty("name").GetString(),
            assignment.GetProperty("unit") is { ValueKind: JsonValueKind.Object } unit ? unit.GetProperty("code").GetString() : null,
            assignment.GetProperty("includeSubUnits").GetBoolean());
    }

    private static (bool Gives, string? Reason) Verdict(JsonElement item) =>
        (item.GetProperty("gives").GetBoolean(), item.GetProperty("reason").GetString());

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }
}
