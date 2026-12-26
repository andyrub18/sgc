using System.Net;
using Npgsql;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Identity.InvitationsTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.ImportTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// Deactivating and reactivating a user (Phase 1 task D5): <c>POST /api/v1/users/{id}/deactivate</c> and <c>/reactivate</c>, with
/// <c>identity.users.manage</c>, in the request's tenant only. The identity provider is <see cref="FakeIdentityProvider"/>, whose account follows
/// through the events' handler (<see cref="ProviderAccountTests"/>). <see cref="DeactivationFlowTests"/> shows the sessions ending, with Keycloak.
/// </summary>
public sealed class DeactivationTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Past = "2025-01-06T08:00:00-05:00";

    private const string UsersLock = "identity.users";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Deactivating

    [Fact]
    public async Task Deactivate_Returns204_DisablesTheProvidersAccount_EndsItsSessions_AndTheLogRecordsIt_WithThePreviousStatus()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");

        await SendOkAsync(host, DeactivatePath(marie));

        Assert.Equal("Deactivated", await StatusAsync(host, marie));
        var subject = await SubjectAsync(host, marie);
        Assert.Equal([(subject, false)], host.IdentityProvider.SetEnabledCalls);
        Assert.Equal([subject], host.IdentityProvider.EndSessionsCalls);
        var entry = (await host.AuditEntriesAsync()).Last();
        Assert.Equal("identity.user.deactivated", entry.Action);
        Assert.Equal((UserId?)host.AdminId, entry.ActorUserId);
        Assert.Equal(("user", marie.ToString(), "Marie Joseph"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
        AssertData("""{"previousStatus":"active"}""", entry);
    }

    [Fact]
    public async Task Deactivate_OfAnInvitedUser_WithdrawsTheInvitation_WhichCantBeSentAgain()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");

        await SendOkAsync(host, DeactivatePath(ada));

        var user = Assert.Single(await InvitedAsync(host));
        Assert.Equal("Deactivated", user.Status);
        Assert.Equal([(user.Subject, false)], host.IdentityProvider.SetEnabledCalls);
        AssertData("""{"previousStatus":"invited"}""", (await host.AuditEntriesAsync()).Last());
        await AssertRefusedAsync(host, ResendPath(ada), "identity.invitation.not_pending");
    }

    [Fact]
    public async Task Deactivate_LeavesTheUsersAssignmentsAndRoleAssignments()
    {
        // §1: they come back with the user, and the org chart shows the holder as deactivated.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, await PositionAsync(host, await UnitAsync(host, "PV"), "CAI"), marie);
        await GrantAsync(host, await RoleAsync(host, "Auditeur", "audit.read"), "user", marie.Value, validFrom: Past);

        await SendOkAsync(host, DeactivatePath(marie));

        Assert.Equal(
            [(1L, 1L)],
            await PostgresFixture.QueryAsync(
                host.Database.Superuser,
                $"""
                 SELECT (SELECT count(*) FROM organization.assignments WHERE user_id = '{marie}' AND ends_at IS NULL),
                        (SELECT count(*) FROM access.role_assignments WHERE principal_id = '{marie}' AND valid_to IS NULL)
                 """,
                reader => (reader.GetInt64(0), reader.GetInt64(1)),
                Ct));
    }

    [Fact]
    public async Task Deactivate_OfOneself_Is409_AndChangesNothing()
    {
        // Another administrator holds Tenant Admin too, so the last-admin rule isn't what refuses.
        await using var host = await ApiHost.StartAsync(roles);
        await GrantAsync(host, await TenantAdminAsync(host), "user", (await UserAsync(host, "Marie Joseph")).Value, validFrom: Past);

        await AssertRefusedAsync(host, DeactivatePath(host.AdminId), "identity.user.self_deactivation");

        Assert.Equal("Active", await StatusAsync(host, host.AdminId));
    }

    [Fact]
    public async Task Deactivate_OfTheLastTenantAdmin_Is409_UntilASuccessorHoldsTenantAdmin()
    {
        // Marie manages users through a role of her own, so she may deactivate the tenant's administrator, the only one who counts (ADR-0028).
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await RoleAsync(host, "Gestion des utilisateurs", IdentityPermissions.ManageUsers), "user", marie.Value, validFrom: Past);

        await AssertRefusedAsync(host, DeactivatePath(host.AdminId), "identity.user.last_tenant_admin", new TestUser(marie));
        Assert.Equal("Active", await StatusAsync(host, host.AdminId));
        Assert.Empty(host.IdentityProvider.SetEnabledCalls);

        // The successor first, then the leaver.
        await GrantAsync(host, await TenantAdminAsync(host), "user", (await UserAsync(host, "Jean Pierre")).Value, validFrom: Past);
        await SendOkAsync(host, DeactivatePath(host.AdminId), new TestUser(marie));
        Assert.Equal("Deactivated", await StatusAsync(host, host.AdminId));
    }

    [Fact]
    public async Task Deactivate_OfADeactivatedUser_AndReactivate_OfOneWhoIsnt_Are409_AndPublishNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var paul = await UserAsync(host, "Paul Denis", deactivated: true);
        var ada = await InviteAsync(host, "ada@example.test");
        var before = (await host.AuditEntriesAsync()).Count;

        await AssertRefusedAsync(host, DeactivatePath(paul), "identity.user.already_deactivated");
        await AssertRefusedAsync(host, ReactivatePath(marie), "identity.user.not_deactivated");
        await AssertRefusedAsync(host, ReactivatePath(ada), "identity.user.not_deactivated");

        Assert.Empty(host.IdentityProvider.SetEnabledCalls);
        Assert.Equal(before, (await host.AuditEntriesAsync()).Count);
    }

    // Reactivating

    [Fact]
    public async Task Reactivate_OfAUserWhoSignedIn_MakesThemActive_EnablesTheProvidersAccount_AndTheLogRecordsIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        await SendOkAsync(host, DeactivatePath(marie));

        await SendOkAsync(host, ReactivatePath(marie));

        Assert.Equal("Active", await StatusAsync(host, marie));
        var subject = await SubjectAsync(host, marie);
        Assert.Equal([(subject, false), (subject, true)], host.IdentityProvider.SetEnabledCalls);
        Assert.Single(host.IdentityProvider.EndSessionsCalls); // the deactivation's
        var entry = (await host.AuditEntriesAsync()).Last();
        Assert.Equal("identity.user.reactivated", entry.Action);
        Assert.Equal((UserId?)host.AdminId, entry.ActorUserId);
        Assert.Equal(("user", marie.ToString(), "Marie Joseph"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
        AssertData("""{"status":"active"}""", entry);
    }

    [Fact]
    public async Task Reactivate_OfAUserWhoNeverSignedIn_MakesThemInvited_AndTheInvitationCanBeSentAgain()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await SendOkAsync(host, DeactivatePath(ada));

        await SendOkAsync(host, ReactivatePath(ada));

        Assert.Equal("Invited", await StatusAsync(host, ada));
        AssertData("""{"status":"invited"}""", (await host.AuditEntriesAsync()).Last());
        await SendOkAsync(host, ResendPath(ada));
        Assert.Equal(2, host.IdentityProvider.SendCalls.Count);
    }

    // Serialization

    [Theory]
    [InlineData("deactivate", UsersLock)]
    [InlineData("deactivate", AccessLocks.Roles)]
    [InlineData("reactivate", UsersLock)]
    public async Task EachChange_WaitsForItsLocks(string change, string name)
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph", deactivated: change == "reactivate");
        await using var held = await HeldLock.TakeAsync(host, name);

        var response = host.SendAsync(HttpMethod.Post, change == "deactivate" ? DeactivatePath(marie) : ReactivatePath(marie), TestUser.Admin());
        await HeldLock.WaitForWaitersAsync(host, 1);
        Assert.False(response.IsCompleted);
        await held.ReleaseAsync();

        using var answered = await response;
        Assert.Equal(HttpStatusCode.NoContent, answered.StatusCode);
    }

    [Fact]
    public async Task TwoAdministratorsWhoDeactivateEachOther_AtTheSameMoment_LeaveOneOfTheTwo()
    {
        // Both requests pass the permission check, then wait for the users lock: the second finds that its own administrator is deactivated.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await TenantAdminAsync(host), "user", marie.Value, validFrom: Past);
        await using var held = await HeldLock.TakeAsync(host, UsersLock);
        Task<HttpResponseMessage>[] requests =
        [
            host.SendAsync(HttpMethod.Post, DeactivatePath(marie), TestUser.Admin()),
            host.SendAsync(HttpMethod.Post, DeactivatePath(host.AdminId), new TestUser(marie)),
        ];
        await HeldLock.WaitForWaitersAsync(host, 2);
        await held.ReleaseAsync();

        var responses = await Task.WhenAll(requests);
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
            var refused = Assert.Single(responses, response => response.StatusCode != HttpStatusCode.NoContent);
            Assert.Equal("identity.user.deactivated", (await ReadProblemAsync(refused, 403)).GetProperty("code").GetString());
        }
        finally
        {
            Array.ForEach(responses, response => response.Dispose());
        }

        Assert.Equal(["Active", "Deactivated"], new[] { await StatusAsync(host, marie), await StatusAsync(host, host.AdminId) }.Order());
    }

    [Theory]
    [InlineData("reactivate herself")]
    [InlineData("deactivate Jean")]
    public async Task AnAdministratorDeactivatedWhileTheirRequestWaits_IsRefused_AndChangesNothing(string attempt)
    {
        // Marie's request passed the permission check while she was active, then waited for the lock that her own deactivation held.
        // Jean and the tenant's administrator hold Tenant Admin too, so the last-admin rule isn't what refuses.
        await using var host = await ApiHost.StartAsync(roles);
        var (marie, jean) = (await UserAsync(host, "Marie Joseph"), await UserAsync(host, "Jean Pierre"));
        await GrantAsync(host, await TenantAdminAsync(host), "user", marie.Value, validFrom: Past);
        await GrantAsync(host, await TenantAdminAsync(host), "user", jean.Value, validFrom: Past);
        await using var held = await HeldLock.TakeAsync(host, UsersLock);
        var waiting = host.SendAsync(
            HttpMethod.Post, attempt == "reactivate herself" ? ReactivatePath(marie) : DeactivatePath(jean), new TestUser(marie));
        await HeldLock.WaitForWaitersAsync(host, 1);
        await held.ReleaseAsync($"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{marie}'");

        using var refused = await waiting;

        Assert.Equal("identity.user.deactivated", (await ReadProblemAsync(refused, 403)).GetProperty("code").GetString());
        Assert.Equal(("Deactivated", "Active"), (await StatusAsync(host, marie), await StatusAsync(host, jean)));
    }

    [Fact]
    public async Task ADeactivationAndARevoke_OfTheTwoTenantAdmins_AtTheSameMoment_LeaveOneOfTheTwo()
    {
        // Found with C4: each reads what the other module committed, so without Access's roles lock in both, each could pass.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await TenantAdminAsync(host), "user", marie.Value, validFrom: Past);
        var admins = await AdminAssignmentAsync(host);
        await using var held = await HeldLock.TakeAsync(host, AccessLocks.Roles);
        Task<HttpResponseMessage>[] requests =
        [
            host.SendAsync(HttpMethod.Post, DeactivatePath(marie), TestUser.Admin()),
            host.SendAsync(HttpMethod.Post, $"/api/v1/access/role-assignments/{admins}/revoke", TestUser.Admin()),
        ];
        await HeldLock.WaitForWaitersAsync(host, 2);
        await held.ReleaseAsync();

        // Whichever came first passed.
        var responses = await Task.WhenAll(requests);
        try
        {
            var refused = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Single(responses, response => response.IsSuccessStatusCode);
            Assert.Equal(
                refused == responses[0] ? "identity.user.last_tenant_admin" : "access.role_assignment.last_admin",
                (await ReadProblemAsync(refused, 409)).GetProperty("code").GetString());
        }
        finally
        {
            Array.ForEach(responses, response => response.Dispose());
        }
    }

    // Authorization and input

    [Fact]
    public async Task WithoutThePermission_EachEndpointGets403WithItsCode_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var paul = await UserAsync(host, "Paul Denis", deactivated: true);

        foreach (var path in new[] { DeactivatePath(marie), ReactivatePath(paul) })
        {
            using var response = await host.SendAsync(HttpMethod.Post, path, TestUser.Reader());
            using var anonymous = await host.SendAsync(HttpMethod.Post, path, user: null);
            using var withoutCsrf = await host.SendAsync(HttpMethod.Post, path, TestUser.Admin(), csrf: false);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
            Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        }

        Assert.Equal(("Active", "Deactivated"), (await StatusAsync(host, marie), await StatusAsync(host, paul)));
    }

    [Fact]
    public async Task AnotherTenantsUser_OrAnUnknownOne_IsNotFound_AndStaysAsTheyWere_AndAMalformedId_Is400()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var marie = await UserAsync(demo, "Marie Joseph");
        var paul = await UserAsync(demo, "Paul Denis", deactivated: true);

        foreach (var path in new[] { DeactivatePath(marie), ReactivatePath(paul), DeactivatePath(UserId.New()), ReactivatePath(UserId.New()) })
        {
            using var response = await acme.SendAsync(HttpMethod.Post, path, TestUser.Admin());
            Assert.Equal("identity.user.unknown", (await ReadProblemAsync(response, 404)).GetProperty("code").GetString());
        }

        foreach (var action in new[] { "deactivate", "reactivate" })
        {
            using var malformed = await demo.SendAsync(HttpMethod.Post, $"/api/v1/users/marie/{action}", TestUser.Admin());
            Assert.Equal("http.bad_request", (await ReadProblemAsync(malformed, 400)).GetProperty("code").GetString());
        }

        Assert.Equal(("Active", "Deactivated"), (await StatusAsync(demo, marie), await StatusAsync(demo, paul)));
    }

    internal static string DeactivatePath(UserId user) => $"/api/v1/users/{user}/deactivate";

    internal static string ReactivatePath(UserId user) => $"/api/v1/users/{user}/reactivate";

    /// <summary>Sends the request, by default as the tenant's administrator, checks that it succeeded, and waits until its events are handled.</summary>
    internal static Task SendOkAsync(ApiHost host, string path, TestUser? user = null) =>
        host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(HttpMethod.Post, path, user ?? TestUser.Admin());
            Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        });

    internal static async Task<string> SubjectAsync(ApiHost host, UserId user) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT subject FROM identity.users WHERE id = '{user}'", reader => reader.GetString(0), Ct));

    private static async Task<string> StatusAsync(ApiHost host, UserId user) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser, $"SELECT status FROM identity.users WHERE id = '{user}'", reader => reader.GetString(0), Ct));

    private static async Task AssertRefusedAsync(ApiHost host, string path, string code, TestUser? user = null)
    {
        using var response = await host.SendAsync(HttpMethod.Post, path, user ?? TestUser.Admin());
        Assert.Equal(code, (await ReadProblemAsync(response, 409)).GetProperty("code").GetString());
    }

    // One of the Host's tenant's locks, held by a connection of the test, as another request's transaction would hold it.
    private sealed class HeldLock : IAsyncDisposable
    {
        private readonly NpgsqlConnection _connection;
        private readonly NpgsqlTransaction _transaction;

        private HeldLock(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        public static async Task<HeldLock> TakeAsync(ApiHost host, string name)
        {
            var connection = new NpgsqlConnection(host.Database.Superuser);
            await connection.OpenAsync(Ct);
            var transaction = await connection.BeginTransactionAsync(Ct);
            await using var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", connection, transaction);
            command.Parameters.AddWithValue($"{name}:{host.TenantId}");
            await command.ExecuteNonQueryAsync(Ct);
            return new HeldLock(connection, transaction);
        }

        // Until as many of the Host's requests wait for an advisory lock, or 10 seconds have passed.
        public static async Task WaitForWaitersAsync(ApiHost host, int count)
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                var waiting = Assert.Single(await PostgresFixture.QueryAsync(
                    host.Database.Superuser,
                    """
                    SELECT count(*) FROM pg_locks
                    WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                    """,
                    reader => reader.GetInt64(0),
                    Ct));
                if (waiting >= count)
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
            }

            Assert.Fail($"Fewer than {count} requests waited for the lock.");
        }

        // Commits, after a change made under the lock if any, as the request that held it would have made it.
        public async Task ReleaseAsync(string? change = null)
        {
            if (change is not null)
            {
                await using var command = new NpgsqlCommand(change, _connection, _transaction);
                await command.ExecuteNonQueryAsync(Ct);
            }

            await _transaction.CommitAsync(Ct);
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
