using System.Net;
using System.Text.Json;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// The role assignments (Phase 1 task C4): <c>GET /api/v1/access/role-assignments</c>, <c>POST</c>, <c>PUT /{id}/end</c> and <c>POST /{id}/revoke</c>,
/// with <c>access.roles.read</c> and <c>access.assignments.manage</c> (Tenant Admin's: <c>TestUser.Admin()</c>), in the request's tenant only,
/// and last-admin protection (ADR-0028). The audit entries are in <see cref="RoleAssignmentFactsTests"/>, the authz version in
/// <see cref="AccessAuthzVersionTests"/>.
/// </summary>
public sealed class RoleAssignmentsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string RoleAssignments = "/api/v1/access/role-assignments";

    private const string Structure = "organization.structure.manage";

    private const string Assignments = "organization.assignments.manage";

    private const string AuditRead = "audit.read";

    private const string Past = "2025-01-06T08:00:00-05:00";

    private const string Future = "2030-01-01T00:00:00Z";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Grant

    [Fact]
    public async Task Create_AtTenantScope_ToAUser_Returns201_StartingNow_WithNoEnd_AndStoresIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var before = TimeProvider.System.GetUtcNow();

        using var response = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(), new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = (Guid?)null });

        var after = TimeProvider.System.GetUtcNow();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
        var created = await ReadJsonAsync(response);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(
            (auditor.Value, "Auditeur", "user", marie.Value, "Marie Joseph", JsonValueKind.Null, false, JsonValueKind.Null, "current", ""),
            (created.GetProperty("role").GetProperty("id").GetGuid(), created.GetProperty("role").GetProperty("name").GetString(),
             created.GetProperty("principal").GetProperty("type").GetString(), created.GetProperty("principal").GetProperty("id").GetGuid(),
             created.GetProperty("principal").GetProperty("name").GetString(), created.GetProperty("unit").ValueKind,
             created.GetProperty("includeSubUnits").GetBoolean(), created.GetProperty("validTo").ValueKind, created.GetProperty("state").GetString(),
             string.Join(' ', Ineffective(created))));
        var validFrom = created.GetProperty("validFrom").GetDateTimeOffset();
        Assert.InRange(validFrom, before.AddTicks(-10), after);
        var stored = Assert.Single(await StoredAsync(host));
        Assert.Equal(
            (id, host.TenantId.Value, auditor.Value, "User", marie.Value, (Guid?)null, false, validFrom, (DateTimeOffset?)null),
            (stored.Id, stored.TenantId, stored.RoleId, stored.PrincipalType, stored.PrincipalId, stored.UnitId, stored.IncludeSubUnits, stored.ValidFrom,
             stored.ValidTo));
    }

    [Fact]
    public async Task Create_OnAUnitAndItsSubUnits_ToAPosition_KeepsItsDatesInUtc_AndListsTheTenantReachPermissionsThatGiveNothingThere()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branchManager = await RoleAsync(host, "Responsable d'agence", Structure, Assignments, AuditRead);
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");

        using var onTheBranch = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new
            {
                roleId = branchManager.Value,
                principalType = "position",
                principalId = director.Value,
                unitId = branch.Value,
                includeSubUnits = true,
                validFrom = "2025-03-01T08:00:00.1234567-05:00",
                validTo = "2030-06-30T00:00:00-04:00",
            });
        using var onTheTenant = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = branchManager.Value, principalType = "position", principalId = director.Value, unitId = (Guid?)null });

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (onTheBranch.StatusCode, onTheTenant.StatusCode));
        var created = await ReadJsonAsync(onTheBranch);
        Assert.Equal(
            ("position", "Poste DIR", "DIR", branch.Value, "PV", "Unité PV", true, "2025-03-01T13:00:00.123456+00:00", "2030-06-30T04:00:00+00:00", "current"),
            (created.GetProperty("principal").GetProperty("type").GetString(), created.GetProperty("principal").GetProperty("name").GetString(),
             created.GetProperty("principal").GetProperty("code").GetString(), created.GetProperty("unit").GetProperty("id").GetGuid(),
             created.GetProperty("unit").GetProperty("code").GetString(), created.GetProperty("unit").GetProperty("name").GetString(),
             created.GetProperty("includeSubUnits").GetBoolean(), created.GetProperty("validFrom").GetString(), created.GetProperty("validTo").GetString(),
             created.GetProperty("state").GetString()));
        Assert.Equal([AuditRead], Ineffective(created));
        Assert.Empty(Ineffective(await ReadJsonAsync(onTheTenant)));
    }

    [Fact]
    public async Task Create_OfTenantAdmin_OnAUnit_Is409_AndAtTenantScope_IsGranted()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var marie = await UserAsync(host, "Marie Joseph");
        var branch = await UnitAsync(host, "PV");

        using var onAUnit = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(), new { roleId = tenantAdmin.Value, principalType = "user", principalId = marie.Value, unitId = branch.Value });

        Assert.Equal("access.role_assignment.tenant_scope_only", (await ReadProblemAsync(onAUnit, 409)).GetProperty("code").GetString());
        Assert.Empty(await StoredAsync(host));
        await GrantAsync(host, tenantAdmin, "user", marie.Value);
    }

    [Fact]
    public async Task Create_ForAPrincipalUnitOrRoleThatDoesntExist_Is404_ForADeactivatedUser_AnArchivedPositionOrUnit_409()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var paul = await UserAsync(host, "Paul Denis", deactivated: true);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var closed = await UnitAsync(host, "OLD");
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{cashier}/archive");
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{closed}/archive");

        (string Code, int Status)[] expected =
        [
            ("access.role_assignment.user_not_found", 404),
            ("access.role_assignment.position_not_found", 404),
            ("access.role_assignment.unit_not_found", 404),
            ("access.role.not_found", 404),
            ("access.role_assignment.user_deactivated", 409),
            ("access.role_assignment.position_archived", 409),
            ("access.role_assignment.unit_archived", 409),
        ];
        object[] bodies =
        [
            new { roleId = auditor.Value, principalType = "user", principalId = Guid.CreateVersion7(), unitId = (Guid?)null },
            new { roleId = auditor.Value, principalType = "position", principalId = marie.Value, unitId = (Guid?)null }, // a user's id isn't a position's
            new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = Guid.CreateVersion7() },
            new { roleId = Guid.CreateVersion7(), principalType = "user", principalId = marie.Value, unitId = (Guid?)null },
            new { roleId = auditor.Value, principalType = "user", principalId = paul.Value, unitId = (Guid?)null },
            new { roleId = auditor.Value, principalType = "position", principalId = cashier.Value, unitId = (Guid?)null },
            new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = closed.Value },
        ];

        foreach (var (body, (code, status)) in bodies.Zip(expected))
        {
            using var response = await host.SendAsync(HttpMethod.Post, RoleAssignments, TestUser.Admin(), body);
            Assert.Equal(code, (await ReadProblemAsync(response, status)).GetProperty("code").GetString());
        }

        Assert.Empty(await StoredAsync(host));
    }

    [Fact]
    public async Task Create_ThatOverlapsTheSameGrant_Is409_ButOnAnotherScopeOrAfterItsEnd_IsGranted()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var branch = await UnitAsync(host, "PV");
        await GrantAsync(host, auditor, "user", marie.Value, branch, validTo: "2030-01-01T00:00:00Z");

        using var overlapping = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = branch.Value, validFrom = "2029-12-31T00:00:00Z" });

        Assert.Equal("access.role_assignment.already_assigned", (await ReadProblemAsync(overlapping, 409)).GetProperty("code").GetString());
        await GrantAsync(host, auditor, "user", marie.Value, branch, includeSubUnits: true);
        await GrantAsync(host, auditor, "user", marie.Value, unit: null);
        await GrantAsync(host, auditor, "user", marie.Value, branch, validFrom: "2030-01-01T00:00:00Z");
        Assert.Equal(4, (await StoredAsync(host)).Count);
    }

    [Fact]
    public async Task TheDatabase_RefusesASecondOpenGrant_OfTheSameRolePrincipalAndScope_EvenWithoutTheLock()
    {
        // A writer that skipped the roles lock: the unique index still refuses two grants with no end, which always overlap.
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, auditor, "user", marie.Value);

        string Insert(string? validTo) =>
            "INSERT INTO access.role_assignments (id, tenant_id, role_id, principal_type, principal_id, unit_id, include_sub_units, valid_from, valid_to) " +
            $"VALUES ('{Guid.CreateVersion7()}', '{host.TenantId}', '{auditor}', 'User', '{marie}', NULL, false, now(), " +
            $"{(validTo is null ? "NULL" : $"'{validTo}'")})";

        var second = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => PostgresFixture.ExecuteAsync(host.Database.Superuser, Insert(null), Ct));
        Assert.Equal("ux_role_assignments_one_open_grant", second.ConstraintName);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, Insert("2099-01-01T00:00:00Z"), Ct);
        Assert.Equal(2, (await StoredAsync(host)).Count);
    }

    [Fact]
    public async Task Create_WithAnInvalidBody_Is400_AndStoresNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");

        using var missing = await host.SendAsync(HttpMethod.Post, RoleAssignments, TestUser.Admin(), new { });
        using var subUnits = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = auditor.Value, principalType = "user", principalId = Guid.Empty, unitId = (Guid?)null, includeSubUnits = true });
        using var badType = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(), new { roleId = auditor.Value, principalType = "group", principalId = marie.Value, unitId = (Guid?)null });
        using var noOffset = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = (Guid?)null, validFrom = "2026-01-01T00:00:00" });
        using var endFirst = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = (Guid?)null, validFrom = "2031-01-01T00:00:00Z", validTo = "2030-01-01T00:00:00Z" });
        using var endPast = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = auditor.Value, principalType = "user", principalId = marie.Value, unitId = (Guid?)null, validFrom = "2024-01-01T00:00:00Z", validTo = "2025-01-01T00:00:00Z" });

        Assert.Equal(
            [("principalId", "validation.required"), ("principalType", "validation.required"), ("roleId", "validation.required"), ("unitId", "validation.required")],
            FieldCodes(await ReadProblemAsync(missing, 400)));
        Assert.Equal(
            [("includeSubUnits", "access.role_assignment.sub_units_without_unit"), ("principalId", "validation.required")],
            FieldCodes(await ReadProblemAsync(subUnits, 400)));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badType, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(noOffset, 400)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.end_not_after_start", (await ReadProblemAsync(endFirst, 400)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.end_in_past", (await ReadProblemAsync(endPast, 400)).GetProperty("code").GetString());
        Assert.Empty(await StoredAsync(host));
    }

    // Change the end, revoke

    [Fact]
    public async Task ChangeEnd_MovesTheEndLaterOrEarlier_OrRemovesIt_AndRefusesThePast_AndAnEndedOne()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await GrantAsync(host, auditor, "user", marie.Value, validFrom: Past, validTo: "2030-01-01T00:00:00Z");

        var later = await ChangeEndAsync(host, assignment, "2031-06-30T00:00:00-04:00");
        var earlier = await ChangeEndAsync(host, assignment, "2029-01-01T00:00:00Z");
        var none = await ChangeEndAsync(host, assignment, null);

        Assert.Equal(
            ("2031-06-30T04:00:00+00:00", "2029-01-01T00:00:00+00:00", JsonValueKind.Null),
            (later.GetProperty("validTo").GetString(), earlier.GetProperty("validTo").GetString(), none.GetProperty("validTo").ValueKind));
        Assert.Null(Assert.Single(await StoredAsync(host)).ValidTo);

        using var past = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{assignment}/end", TestUser.Admin(), new { validTo = "2025-06-01T00:00:00Z" });
        using var missing = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{assignment}/end", TestUser.Admin(), new { });
        Assert.Equal("access.role_assignment.end_in_past", (await ReadProblemAsync(past, 400)).GetProperty("code").GetString());
        Assert.Equal([("validTo", "validation.required")], FieldCodes(await ReadProblemAsync(missing, 400)));

        await RevokeAsync(host, assignment);
        using var ended = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{assignment}/end", TestUser.Admin(), new { validTo = (string?)null });
        Assert.Equal("access.role_assignment.ended", (await ReadProblemAsync(ended, 409)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ChangeEnd_ThatWouldOverlapALaterSameGrant_Is409_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var branch = await UnitAsync(host, "PV");
        var first = await GrantAsync(host, auditor, "user", marie.Value, branch, validTo: Future);
        await GrantAsync(host, auditor, "user", marie.Value, branch, validFrom: Future);
        var before = await StoredAsync(host);

        using var noEnd = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{first}/end", TestUser.Admin(), new { validTo = (string?)null });
        using var later = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{first}/end", TestUser.Admin(), new { validTo = "2031-01-01T00:00:00Z" });

        Assert.Equal("access.role_assignment.already_assigned", (await ReadProblemAsync(noEnd, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.already_assigned", (await ReadProblemAsync(later, 409)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
        await ChangeEndAsync(host, first, "2029-01-01T00:00:00Z");
    }

    [Fact]
    public async Task Revoke_EndsACurrentOneNow_KeepsTheRow_AndWithdrawsAFutureOne_WhichTheListLeavesOut()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var current = await GrantAsync(host, auditor, "user", marie.Value, validFrom: Past);
        var future = await GrantAsync(host, auditor, "user", marie.Value, validFrom: Future, validTo: "2031-01-01T00:00:00Z", includeSubUnits: false, unit: await UnitAsync(host, "PV"));
        var before = TimeProvider.System.GetUtcNow();

        var revoked = await RevokeAsync(host, current);
        var withdrawn = await RevokeAsync(host, future);

        Assert.Equal(("past", "withdrawn"), (revoked.GetProperty("state").GetString(), withdrawn.GetProperty("state").GetString()));
        Assert.InRange(revoked.GetProperty("validTo").GetDateTimeOffset(), before.AddTicks(-10), TimeProvider.System.GetUtcNow());
        Assert.Equal(withdrawn.GetProperty("validFrom").GetDateTimeOffset(), withdrawn.GetProperty("validTo").GetDateTimeOffset());
        Assert.Equal(2, (await StoredAsync(host)).Count);
        Assert.Equal(
            [current.Value, (await AdminAssignmentAsync(host)).Value], // and the tenant's administrator's, since 2000
            Items(await GetOkAsync(host, RoleAssignments)).Select(item => item.GetProperty("id").GetGuid()));

        using var again = await host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{current}/revoke", TestUser.Admin());
        Assert.Equal("access.role_assignment.ended", (await ReadProblemAsync(again, 409)).GetProperty("code").GetString());
    }

    // Last-admin protection (ADR-0028)

    [Fact]
    public async Task TheLastAdmin_CantBeRevokedOrGivenAnEnd_UntilAnotherUserHoldsTenantAdmin()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var marie = await UserAsync(host, "Marie Joseph");
        var maries = await GrantAsync(host, tenantAdmin, "user", marie.Value, validFrom: Past);
        await AdminStopsCountingAsync(host);

        using var revoke = await host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{maries}/revoke", TestUser.Admin());
        using var end = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{maries}/end", TestUser.Admin(), new { validTo = Future });
        using var noEnd = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{maries}/end", TestUser.Admin(), new { validTo = (string?)null });

        Assert.Equal("access.role_assignment.last_admin", (await ReadProblemAsync(revoke, 409)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.last_admin", (await ReadProblemAsync(end, 409)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, noEnd.StatusCode); // no change
        Assert.Null(Assert.Single(await StoredAsync(host)).ValidTo);

        // The successor first, then the leaver.
        await GrantAsync(host, tenantAdmin, "user", (await UserAsync(host, "Jean Pierre")).Value, validFrom: Past);
        await ChangeEndAsync(host, maries, Future);
        await RevokeAsync(host, maries);
    }

    [Fact]
    public async Task OnlyAnAssignmentToAnActiveUser_Started_WithNoEnd_Counts()
    {
        // Each of these holds Tenant Admin, and none counts: Marie's is still the last that does.
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var maries = await GrantAsync(host, tenantAdmin, "user", (await UserAsync(host, "Marie Joseph")).Value, validFrom: Past);
        await AdminStopsCountingAsync(host);
        var director = await PositionAsync(host, await UnitAsync(host, "DG"), "DIR");
        var toAPosition = await GrantAsync(host, tenantAdmin, "position", director.Value, validFrom: Past);
        var future = await GrantAsync(host, tenantAdmin, "user", (await UserAsync(host, "Jean Pierre")).Value, validFrom: Future);
        var ending = await GrantAsync(host, tenantAdmin, "user", (await UserAsync(host, "Rose Célestin")).Value, validFrom: Past, validTo: Future);
        var paul = await UserAsync(host, "Paul Denis");
        var deactivated = await GrantAsync(host, tenantAdmin, "user", paul.Value, validFrom: Past);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{paul}'", Ct);

        // An invited user (D3) hasn't signed in yet, and may never: they don't count either.
        var luc = await UserAsync(host, "Luc Augustin");
        var invited = await GrantAsync(host, tenantAdmin, "user", luc.Value, validFrom: Past);
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Invited' WHERE id = '{luc}'", Ct);

        using var refused = await host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{maries}/revoke", TestUser.Admin());

        Assert.Equal("access.role_assignment.last_admin", (await ReadProblemAsync(refused, 409)).GetProperty("code").GetString());
        foreach (var other in new[] { toAPosition, future, ending, deactivated, invited })
        {
            await RevokeAsync(host, other);
        }
    }

    [Fact]
    public async Task TwoAdministratorsWhoRevokeEachOther_AtTheSameMoment_LeaveOneOfTheTwo()
    {
        // The Done-when of task C4. Each revoke is fine alone; together they'd leave no admin. The roles lock serializes them,
        // so the second sees that its target is the last one that counts.
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var survivor = await GrantAsync(host, tenantAdmin, "user", (await UserAsync(host, "Administrateur 0")).Value, validFrom: Past);
        await AdminStopsCountingAsync(host);

        for (var round = 1; round <= 5; round++)
        {
            var newcomer = await GrantAsync(host, tenantAdmin, "user", (await UserAsync(host, $"Administrateur {round}")).Value, validFrom: Past);
            var revokes = await Task.WhenAll(
                host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{survivor}/revoke", TestUser.Admin()),
                host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{newcomer}/revoke", TestUser.Admin()));

            try
            {
                Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], revokes.Select(revoke => revoke.StatusCode).Order());
                var refused = Assert.Single(revokes, revoke => revoke.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal("access.role_assignment.last_admin", (await ReadJsonAsync(refused)).GetProperty("code").GetString());
                survivor = revokes[0].StatusCode == HttpStatusCode.Conflict ? survivor : newcomer;
            }
            finally
            {
                foreach (var revoke in revokes)
                {
                    revoke.Dispose();
                }
            }

            var open = (await StoredAsync(host)).Where(assignment => assignment.ValidTo is null).ToList();
            Assert.Equal(survivor.Value, Assert.Single(open).Id);
        }
    }

    // List

    [Fact]
    public async Task List_ReturnsTheLatestStartFirst_APageAtATime_WithCurrentNames_FilteredByRolePrincipalOrUnit()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var manager = await RoleAsync(host, "Responsable d'agence", Structure);
        var marie = await UserAsync(host, "Marie Joseph");
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        var first = await GrantAsync(host, auditor, "user", marie.Value, validFrom: "2025-01-01T00:00:00Z");
        var second = await GrantAsync(host, manager, "position", director.Value, branch, includeSubUnits: true, validFrom: "2025-02-01T00:00:00Z");
        var third = await GrantAsync(host, manager, "user", marie.Value, branch, validFrom: "2025-03-01T00:00:00Z");
        var fourth = await GrantAsync(host, auditor, "position", director.Value, validFrom: Future);

        var firstPage = await GetOkAsync(host, $"{RoleAssignments}?pageSize=3");
        var secondPage = await GetOkAsync(host, $"{RoleAssignments}?pageSize=3&cursor={Uri.EscapeDataString(firstPage.GetProperty("nextCursor").GetString()!)}");

        Assert.Equal([fourth.Value, third.Value, second.Value], Ids(firstPage));
        Assert.Equal([first.Value, (await AdminAssignmentAsync(host)).Value], Ids(secondPage)); // the tenant's administrator's, since 2000
        Assert.Equal(JsonValueKind.Null, secondPage.GetProperty("nextCursor").ValueKind);
        Assert.Equal(
            [("future", "Poste DIR"), ("current", "Marie Joseph"), ("current", "Poste DIR")],
            Items(firstPage).Select(item => (item.GetProperty("state").GetString(), item.GetProperty("principal").GetProperty("name").GetString())));
        Assert.Equal([fourth.Value, first.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?roleId={auditor}")));
        Assert.Equal([third.Value, first.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?principalType=user&principalId={marie}")));
        Assert.Equal([fourth.Value, second.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?principalType=position&principalId={director}")));
        Assert.Equal([third.Value, second.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?unitId={branch}")));
        Assert.Equal([third.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?unitId={branch}&roleId={manager}&principalType=user&principalId={marie}")));

        // Names are read when listed: a rename shows.
        await SendOkAsync(host, HttpMethod.Put, $"{Roles}/{auditor}", new { name = "Contrôle interne", description = "", permissions = new[] { AuditRead }, version = await RoleVersionAsync(host, auditor) });
        Assert.Equal("Contrôle interne", Items(await GetOkAsync(host, $"{RoleAssignments}?roleId={auditor}"))[0].GetProperty("role").GetProperty("name").GetString());
    }

    [Fact]
    public async Task List_FilteredByEnded_GivesThePastOnes_OrTheOthers_FutureIncluded_BeforeItPages()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var current = await GrantAsync(host, auditor, "user", (await UserAsync(host, "Marie Joseph")).Value, validFrom: "2025-01-01T00:00:00Z");
        var past = await GrantAsync(host, auditor, "user", (await UserAsync(host, "Jean Pierre")).Value, validFrom: "2025-04-01T00:00:00Z");
        var ending = await GrantAsync(host, auditor, "user", (await UserAsync(host, "Paul Denis")).Value, validFrom: "2025-03-01T00:00:00Z", validTo: Future);
        var future = await GrantAsync(host, auditor, "user", (await UserAsync(host, "Rose Célestin")).Value, validFrom: Future);
        var withdrawn = await GrantAsync(host, auditor, "user", (await UserAsync(host, "Anne Louis")).Value, validFrom: Future);
        await RevokeAsync(host, past);
        await RevokeAsync(host, withdrawn);

        Assert.Equal([past.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?ended=true")));
        Assert.Equal([future.Value, ending.Value, current.Value], Ids(await GetOkAsync(host, $"{RoleAssignments}?roleId={auditor}&ended=false")));

        // The past one starts between the first page's two: it takes no place there.
        var firstPage = await GetOkAsync(host, $"{RoleAssignments}?roleId={auditor}&ended=false&pageSize=2");
        var secondPage = await GetOkAsync(
            host, $"{RoleAssignments}?roleId={auditor}&ended=false&pageSize=2&cursor={Uri.EscapeDataString(firstPage.GetProperty("nextCursor").GetString()!)}");
        Assert.Equal([future.Value, ending.Value], Ids(firstPage));
        Assert.Equal([current.Value], Ids(secondPage));
        Assert.Equal(JsonValueKind.Null, secondPage.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task List_SaysAPositionsUnit_AndWhoIsDeactivatedOrArchivedNow()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var branch = await UnitAsync(host, "PV");
        var director = await PositionAsync(host, branch, "DIR");
        // Given for the whole organization: the position's unit isn't where the role counts.
        await GrantAsync(host, auditor, "user", marie.Value, validFrom: "2025-01-01T00:00:00Z");
        await GrantAsync(host, auditor, "position", director.Value, validFrom: "2025-02-01T00:00:00Z");

        async Task<List<(string? Name, string? Unit, bool IsInactive)>> PrincipalsAsync() =>
        [
            .. Items(await GetOkAsync(host, $"{RoleAssignments}?roleId={auditor}")).Select(item => item.GetProperty("principal")).Select(principal => (
                principal.GetProperty("name").GetString(),
                principal.GetProperty("unit") is { ValueKind: JsonValueKind.Object } unit ? unit.GetProperty("name").GetString() : null,
                principal.GetProperty("isInactive").GetBoolean())),
        ];

        Assert.Equal([("Poste DIR", "Unité PV", false), ("Marie Joseph", null, false)], await PrincipalsAsync());

        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{marie}'", Ct);
        await SendOkAsync(host, HttpMethod.Post, $"{Positions}/{director}/archive");

        Assert.Equal([("Poste DIR", "Unité PV", true), ("Marie Joseph", null, true)], await PrincipalsAsync());
    }

    [Fact]
    public async Task List_WithInvalidFilters_Is400()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var badType = await host.SendAsync(HttpMethod.Get, $"{RoleAssignments}?principalType=User&principalId={Guid.CreateVersion7()}", TestUser.Admin());
        using var halfPrincipal = await host.SendAsync(HttpMethod.Get, $"{RoleAssignments}?principalType=user", TestUser.Admin());
        using var badPage = await host.SendAsync(HttpMethod.Get, $"{RoleAssignments}?pageSize=0&cursor=x", TestUser.Admin());
        using var badId = await host.SendAsync(HttpMethod.Get, $"{RoleAssignments}?roleId=nope", TestUser.Admin());
        using var badEnded = await host.SendAsync(HttpMethod.Get, $"{RoleAssignments}?ended=past", TestUser.Admin());

        Assert.Equal([("principalType", "validation.format")], FieldCodes(await ReadProblemAsync(badType, 400)));
        Assert.Equal([("principalId", "validation.required")], FieldCodes(await ReadProblemAsync(halfPrincipal, 400)));
        Assert.Equal([("cursor", "validation.format"), ("pageSize", "validation.range")], FieldCodes(await ReadProblemAsync(badPage, 400)));
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badEnded, 400)).GetProperty("code").GetString());
    }

    // Deleting a role

    [Fact]
    public async Task ARole_WithARoleAssignment_EvenARevokedOne_CantBeDeleted()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        await RevokeAsync(host, await GrantAsync(host, auditor, "user", (await UserAsync(host, "Marie Joseph")).Value, validFrom: Past));

        using var delete = await host.SendAsync(HttpMethod.Delete, $"{Roles}/{auditor}", TestUser.Admin());

        Assert.Equal("access.role.has_assignments", (await ReadProblemAsync(delete, 409)).GetProperty("code").GetString());
        Assert.Contains(auditor.Value, Ids(await GetOkAsync(host, Roles)));
    }

    // Authorization and tenancy

    [Fact]
    public async Task WithoutThePermission_EachEndpointGets403WithItsCode_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await GrantAsync(host, auditor, "user", marie.Value);
        var before = await StoredAsync(host);

        foreach (var (method, path, body) in Endpoints(auditor, marie, assignment))
        {
            using var response = await host.SendAsync(method, path, TestUser.Reader(), body);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task WithoutASession_EachEndpointGets401_AndEachWriteWithoutTheCsrfHeader_403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var auditor = await RoleAsync(host, "Auditeur", AuditRead);
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await GrantAsync(host, auditor, "user", marie.Value);

        foreach (var (method, path, body) in Endpoints(auditor, marie, assignment))
        {
            using var anonymous = await host.SendAsync(method, path, user: null, body);
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
            if (method != HttpMethod.Get)
            {
                using var withoutCsrf = await host.SendAsync(method, path, TestUser.Admin(), body, csrf: false);
                Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
            }
        }
    }

    [Fact]
    public async Task AnotherTenantsRoleAssignment_IsNotFound_AndStaysAsItWas_AndItsRolePrincipalsAndUnitsAreMissingToo()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var auditor = await RoleAsync(demo, "Auditeur", AuditRead);
        var marie = await UserAsync(demo, "Marie Joseph");
        var assignment = await GrantAsync(demo, auditor, "user", marie.Value, validFrom: Past);
        var acmeAuditor = await RoleAsync(acme, "Auditeur", AuditRead);
        var before = await StoredAsync(demo);

        using var change = await acme.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{assignment}/end", TestUser.Admin(), new { validTo = Future });
        using var revoke = await acme.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{assignment}/revoke", TestUser.Admin());
        using var withTheirRole = await acme.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = auditor.Value, principalType = "user", principalId = (await UserAsync(acme, "Rose Célestin")).Value, unitId = (Guid?)null });
        using var toTheirUser = await acme.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(), new { roleId = acmeAuditor.Value, principalType = "user", principalId = marie.Value, unitId = (Guid?)null });
        var demoBranch = await UnitAsync(demo, "PV");
        var demoDirector = await PositionAsync(demo, demoBranch, "DIR");
        using var toTheirPosition = await acme.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = acmeAuditor.Value, principalType = "position", principalId = demoDirector.Value, unitId = (Guid?)null });
        using var onTheirUnit = await acme.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = acmeAuditor.Value, principalType = "user", principalId = (await UserAsync(acme, "Paul Denis")).Value, unitId = demoBranch.Value });

        Assert.Equal("access.role_assignment.not_found", (await ReadProblemAsync(change, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.not_found", (await ReadProblemAsync(revoke, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role.not_found", (await ReadProblemAsync(withTheirRole, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.user_not_found", (await ReadProblemAsync(toTheirUser, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.position_not_found", (await ReadProblemAsync(toTheirPosition, 404)).GetProperty("code").GetString());
        Assert.Equal("access.role_assignment.unit_not_found", (await ReadProblemAsync(onTheirUnit, 404)).GetProperty("code").GetString());
        Assert.Equal([(await AdminAssignmentAsync(acme)).Value], Ids(await GetOkAsync(acme, RoleAssignments)));
        Assert.Equal(before, await StoredAsync(demo));
    }

    internal static async Task<RoleAssignmentId> GrantAsync(
        ApiHost host,
        RoleId role,
        string principalType,
        Guid principalId,
        OrgUnitId? unit = null,
        bool includeSubUnits = false,
        string? validFrom = null,
        string? validTo = null)
    {
        using var response = await host.SendAsync(
            HttpMethod.Post, RoleAssignments, TestUser.Admin(),
            new { roleId = role.Value, principalType, principalId, unitId = unit?.Value, includeSubUnits, validFrom, validTo });
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return RoleAssignmentId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
    }

    internal static async Task<JsonElement> RevokeAsync(ApiHost host, RoleAssignmentId assignment)
    {
        using var response = await host.SendAsync(HttpMethod.Post, $"{RoleAssignments}/{assignment}/revoke", TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    internal static async Task<JsonElement> ChangeEndAsync(ApiHost host, RoleAssignmentId assignment, string? validTo)
    {
        using var response = await host.SendAsync(HttpMethod.Put, $"{RoleAssignments}/{assignment}/end", TestUser.Admin(), new { validTo });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    /// <summary>The assignment that gives the tenant's administrator Tenant Admin, since 2000 and with no end (<see cref="TestUser.AddToTenantAsync"/>).</summary>
    internal static async Task<RoleAssignmentId> AdminAssignmentAsync(ApiHost host) =>
        RoleAssignmentId.From(Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT id FROM access.role_assignments WHERE principal_id = '{host.AdminId}'", reader => reader.GetGuid(0), Ct)));

    /// <summary>
    /// Gives the tenant's administrator's assignment an end in the future: it keeps giving Tenant Admin, and stops counting for last-admin protection
    /// (ADR-0028), which only an assignment with no end does. Another assignment must count already, or the end is refused: a test's own admins then
    /// are the only ones that count.
    /// </summary>
    internal static async Task AdminStopsCountingAsync(ApiHost host) => await ChangeEndAsync(host, await AdminAssignmentAsync(host), Future);

    // Every tenant's role assignments, read past row-level security, in a stable order, but those of the tenants' administrators (TestUser.AddToTenantAsync).
    internal static async Task<List<StoredRoleAssignment>> StoredAsync(ApiHost host) =>
        (await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT id, tenant_id, role_id, principal_type, principal_id, unit_id, include_sub_units, valid_from, valid_to FROM access.role_assignments ORDER BY id",
            reader => new StoredRoleAssignment(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetGuid(2),
                reader.GetString(3),
                reader.GetGuid(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetBoolean(6),
                reader.GetFieldValue<DateTimeOffset>(7),
                reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8)),
            Ct))
        .Where(assignment => assignment.PrincipalId != TestUser.AdminIn(TenantId.From(assignment.TenantId)).Value)
        .ToList();

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Endpoints(RoleId role, UserId user, RoleAssignmentId assignment) =>
    [
        (HttpMethod.Get, RoleAssignments, null),
        (HttpMethod.Post, RoleAssignments, new { roleId = role.Value, principalType = "user", principalId = user.Value, unitId = (Guid?)null, validFrom = Future }),
        (HttpMethod.Put, $"{RoleAssignments}/{assignment}/end", new { validTo = Future }),
        (HttpMethod.Post, $"{RoleAssignments}/{assignment}/revoke", null),
    ];

    private static async Task SendOkAsync(ApiHost host, HttpMethod method, string path, object? body = null)
    {
        using var response = await host.SendAsync(method, path, TestUser.Admin(), body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode}");
    }

    private static List<JsonElement> Items(JsonElement page) => [.. page.GetProperty("items").EnumerateArray()];

    private static List<Guid> Ids(JsonElement page) => [.. Items(page).Select(item => item.GetProperty("id").GetGuid())];

    private static List<string?> Ineffective(JsonElement assignment) =>
        [.. assignment.GetProperty("ineffectivePermissions").EnumerateArray().Select(permission => permission.GetString())];

    private static List<(string Field, string? Code)> FieldCodes(JsonElement problem)
    {
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        return [.. problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order()];
    }

    internal sealed record StoredRoleAssignment(
        Guid Id,
        Guid TenantId,
        Guid RoleId,
        string PrincipalType,
        Guid PrincipalId,
        Guid? UnitId,
        bool IncludeSubUnits,
        DateTimeOffset ValidFrom,
        DateTimeOffset? ValidTo);
}
