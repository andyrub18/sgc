using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// The assignments' writes (task B4): <c>POST /api/v1/organization/positions/{id}/assignments</c> and <c>POST /assignments/{id}/end</c>.
/// Only a user with <c>organization.assignments.manage</c> (Tenant Admin's: <c>TestUser.Admin()</c>) makes them, in the request's tenant,
/// for a user of that tenant. The audit entries are in <see cref="AssignmentFactsTests"/>.
/// </summary>
public sealed class AssignmentsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    internal const string Assignments = "/api/v1/organization/assignments";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Start_Returns201WithTheAssignment_StartingNow_WithNoEnd_ByDefault()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var cashier = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        var before = TimeProvider.System.GetUtcNow();

        using var response = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = marie.Value, kind = "primary" });

        var after = TimeProvider.System.GetUtcNow();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadJsonAsync(response);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal($"{Assignments}/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal((cashier.Value, marie.Value, "primary", JsonValueKind.Null),
            (created.GetProperty("positionId").GetGuid(), created.GetProperty("userId").GetGuid(), created.GetProperty("kind").GetString(),
             created.GetProperty("endsAt").ValueKind));
        var startsAt = created.GetProperty("startsAt").GetDateTimeOffset();
        Assert.InRange(startsAt, before.AddTicks(-10), after);
        var stored = Assert.Single(await StoredAsync(host));
        Assert.Equal((id, cashier.Value, marie.Value, "Primary", startsAt, (DateTimeOffset?)null, host.TenantId.Value),
            (stored.Id, stored.PositionId, stored.UserId, stored.Kind, stored.StartsAt, stored.EndsAt, stored.TenantId));
    }

    [Fact]
    public async Task Start_WithDates_InThePastOrTheFuture_KeepsThemInUtc()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var cashier = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");
        var marie = await UserAsync(host, "Marie Joseph");

        using var response = await host.SendAsync(
            HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(),
            new { userId = marie.Value, kind = "acting", startsAt = "2025-03-01T08:00:00.1234567-05:00", endsAt = "2030-06-30T00:00:00-04:00" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadJsonAsync(response);
        Assert.Equal(("acting", "2025-03-01T13:00:00.123456+00:00", "2030-06-30T04:00:00+00:00"),
            (created.GetProperty("kind").GetString(), created.GetProperty("startsAt").GetString(), created.GetProperty("endsAt").GetString()));
        var stored = Assert.Single(await StoredAsync(host));
        Assert.Equal(
            (new DateTimeOffset(2025, 3, 1, 13, 0, 0, TimeSpan.Zero).AddTicks(1234560), (DateTimeOffset?)new DateTimeOffset(2030, 6, 30, 4, 0, 0, TimeSpan.Zero)),
            (stored.StartsAt, stored.EndsAt));
    }

    [Fact]
    public async Task APosition_HasSeveralHolders_AndAUser_ActsInSeveralPositions_BesideTheirPrimary()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var director = await PositionAsync(host, branch, "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        var jean = await UserAsync(host, "Jean Pierre");
        var rose = await UserAsync(host, "Rose Michel");

        await AssignAsync(host, cashier, marie);
        await AssignAsync(host, cashier, jean);
        await AssignAsync(host, cashier, rose, kind: "acting");
        await AssignAsync(host, teller, marie, kind: "acting");
        await AssignAsync(host, director, marie, kind: "acting");

        var stored = await StoredAsync(host);
        Assert.Equal(3, stored.Count(assignment => assignment.PositionId == cashier.Value));
        Assert.Equal(["Acting", "Acting", "Primary"], stored.Where(assignment => assignment.UserId == marie.Value).Select(assignment => assignment.Kind).Order());
    }

    [Fact]
    public async Task ASecondPrimary_Gets409_ButReplacingThePrimary_EndsTheCurrentOneAtTheNewStart_InOneTransaction()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        var current = await AssignAsync(host, cashier, marie, startsAt: "2025-01-06T08:00:00-05:00");

        using var refused = await host.SendAsync(HttpMethod.Post, $"{Positions}/{teller}/assignments", TestUser.Admin(), new { userId = marie.Value, kind = "primary" });
        Assert.Equal("organization.assignment.primary_exists", (await ReadProblemAsync(refused, 409)).GetProperty("code").GetString());
        Assert.Single(await StoredAsync(host));

        var replacement = await AssignAsync(host, teller, marie, startsAt: "2027-01-04T08:00:00-05:00", replacePrimary: true);

        var stored = (await StoredAsync(host)).ToDictionary(assignment => assignment.Id);
        Assert.Equal(new DateTimeOffset(2027, 1, 4, 13, 0, 0, TimeSpan.Zero), stored[current.Value].EndsAt);
        Assert.Equal((new DateTimeOffset(2027, 1, 4, 13, 0, 0, TimeSpan.Zero), (DateTimeOffset?)null), (stored[replacement.Value].StartsAt, stored[replacement.Value].EndsAt));
    }

    [Fact]
    public async Task ReplacingAPrimaryThatHasEnded_FromAStartBeforeItsEnd_Gets409_AndItKeepsItsEnd()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        var now = TimeProvider.System.GetUtcNow();
        // In whole seconds, as stored: Postgres keeps microseconds.
        var end = DateTimeOffset.FromUnixTimeSeconds(now.AddDays(-5).ToUnixTimeSeconds());
        var ended = await AssignAsync(host, cashier, marie, startsAt: "2025-01-06T08:00:00-05:00", endsAt: end.ToString("O", CultureInfo.InvariantCulture));

        using var refused = await host.SendAsync(
            HttpMethod.Post, $"{Positions}/{teller}/assignments", TestUser.Admin(),
            new { userId = marie.Value, kind = "primary", startsAt = now.AddDays(-10).ToString("O", CultureInfo.InvariantCulture), replacePrimary = true });

        Assert.Equal("organization.assignment.primary_exists", (await ReadProblemAsync(refused, 409)).GetProperty("code").GetString());
        var stored = Assert.Single(await StoredAsync(host));
        Assert.Equal((ended.Value, (DateTimeOffset?)end), (stored.Id, stored.EndsAt));

        // From its end on, nothing overlaps it: the new primary needs no replacing.
        await AssignAsync(host, teller, marie, startsAt: end.ToString("O", CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AUser_HoldsAPositionOnceAtATime_With409()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var cashier = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, cashier, marie, endsAt: "2030-01-01T00:00:00Z");

        using var acting = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = marie.Value, kind = "acting" });
        using var after = await host.SendAsync(
            HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = marie.Value, kind = "acting", startsAt = "2030-01-01T00:00:00Z" });

        Assert.Equal("organization.assignment.already_holder", (await ReadProblemAsync(acting, 409)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Created, after.StatusCode);
    }

    [Fact]
    public async Task End_Returns200WithTheAssignmentEndedNow_WhichIsNoLongerCurrent()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, cashier, marie, startsAt: "2025-01-06T08:00:00-05:00");
        var before = TimeProvider.System.GetUtcNow();

        using var response = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{assignment}/end", TestUser.Admin());

        var after = TimeProvider.System.GetUtcNow();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var endsAt = (await ReadJsonAsync(response)).GetProperty("endsAt").GetDateTimeOffset();
        Assert.InRange(endsAt, before.AddTicks(-10), after);
        Assert.Equal(endsAt, Assert.Single(await StoredAsync(host)).EndsAt);

        // It counts no more: not as the user's primary assignment, nor as the position's holder, and it can't end again.
        await AssignAsync(host, teller, marie);
        using var archive = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/archive", TestUser.Admin());
        using var again = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{assignment}/end", TestUser.Admin(), new { });
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal("organization.assignment.ended", (await ReadProblemAsync(again, 409)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task End_AtAnInstant_OnlyBringsTheEndCloser_AndWithdrawsAnAssignmentThatHasntStarted()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        var acting = await AssignAsync(host, cashier, marie, kind: "acting", startsAt: "2025-01-06T08:00:00-05:00", endsAt: "2030-01-01T00:00:00Z");
        var future = await AssignAsync(host, teller, marie, startsAt: "2029-01-01T00:00:00Z");

        using var later = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{acting}/end", TestUser.Admin(), new { endsAt = "2031-01-01T00:00:00Z" });
        using var closer = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{acting}/end", TestUser.Admin(), new { endsAt = "2029-06-30T20:00:00-04:00" });
        using var withdrawn = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{future}/end", TestUser.Admin());

        Assert.Equal("organization.assignment.end_after_current", (await ReadProblemAsync(later, 409)).GetProperty("code").GetString());
        Assert.Equal("2029-07-01T00:00:00+00:00", (await ReadJsonAsync(closer)).GetProperty("endsAt").GetString());
        var withdrawnAssignment = await ReadJsonAsync(withdrawn);
        Assert.Equal(withdrawnAssignment.GetProperty("startsAt").GetString(), withdrawnAssignment.GetProperty("endsAt").GetString());
        var stored = (await StoredAsync(host)).ToDictionary(assignment => assignment.Id);
        Assert.Equal(new DateTimeOffset(2029, 7, 1, 0, 0, 0, TimeSpan.Zero), stored[acting.Value].EndsAt);
        Assert.Equal(stored[future.Value].StartsAt, stored[future.Value].EndsAt);
    }

    [Fact]
    public async Task ArchivingAPosition_WithACurrentOrAFutureHolder_Gets409_UntilTheirAssignmentsEnd()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var current = await AssignAsync(host, cashier, await UserAsync(host, "Marie Joseph"), kind: "acting", startsAt: "2025-01-06T08:00:00-05:00");
        var future = await AssignAsync(host, teller, await UserAsync(host, "Jean Pierre"), startsAt: "2029-01-01T00:00:00Z");

        using var withCurrent = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/archive", TestUser.Admin());
        using var withFuture = await host.SendAsync(HttpMethod.Post, $"{Positions}/{teller}/archive", TestUser.Admin());
        Assert.Equal("organization.position.has_holders", (await ReadProblemAsync(withCurrent, 409)).GetProperty("code").GetString());
        Assert.Equal("organization.position.has_holders", (await ReadProblemAsync(withFuture, 409)).GetProperty("code").GetString());

        foreach (var assignment in new[] { current, future })
        {
            using var end = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{assignment}/end", TestUser.Admin());
            Assert.Equal(HttpStatusCode.OK, end.StatusCode);
        }

        using var archivedCashier = await host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/archive", TestUser.Admin());
        using var archivedTeller = await host.SendAsync(HttpMethod.Post, $"{Positions}/{teller}/archive", TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, archivedCashier.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archivedTeller.StatusCode);

        // An archived position takes no holder.
        using var assign = await host.SendAsync(
            HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = (await UserAsync(host, "Rose Michel")).Value, kind = "acting" });
        Assert.Equal("organization.position.archived", (await ReadProblemAsync(assign, 409)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnUnknownUser_OrAnotherTenantsUser_IsNotFound_AndADeactivatedUser_Gets409()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var cashier = await PositionAsync(demo, await UnitAsync(demo, "PV"), "CAI");
        var acmeUser = await UserAsync(acme, "Jean Pierre");
        var deactivated = await UserAsync(demo, "Rose Michel", deactivated: true);

        using var unknown = await demo.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = Guid.NewGuid(), kind = "primary" });
        using var otherTenant = await demo.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = acmeUser.Value, kind = "primary" });
        using var refused = await demo.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = deactivated.Value, kind = "primary" });

        Assert.Equal("organization.assignment.user_not_found", (await ReadProblemAsync(unknown, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.assignment.user_not_found", (await ReadProblemAsync(otherTenant, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.assignment.user_deactivated", (await ReadProblemAsync(refused, 409)).GetProperty("code").GetString());
        Assert.Empty(await StoredAsync(demo));
    }

    [Fact]
    public async Task WithoutThePermission_EachWriteGets403WithItsCode_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var cashier = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, cashier, marie, kind: "acting");
        var before = await StoredAsync(host);

        foreach (var (method, path, body) in Writes(cashier, assignment, await UserAsync(host, "Jean Pierre")))
        {
            using var response = await host.SendAsync(method, path, TestUser.Reader(), body);
            Assert.Equal("authorization.permission_missing", (await ReadProblemAsync(response, 403)).GetProperty("code").GetString());
        }

        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task WithoutASession_EachWriteGets401_AndWithoutTheCsrfHeader_403()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var cashier = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, cashier, marie, kind: "acting");

        foreach (var (method, path, body) in Writes(cashier, assignment, await UserAsync(host, "Jean Pierre")))
        {
            using var anonymous = await host.SendAsync(method, path, user: null, body);
            using var withoutCsrf = await host.SendAsync(method, path, TestUser.Admin(), body, csrf: false);
            Assert.Equal("http.unauthorized", (await ReadProblemAsync(anonymous, 401)).GetProperty("code").GetString());
            Assert.Equal("csrf.header_missing", (await ReadProblemAsync(withoutCsrf, 403)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task AnotherTenantsPositionOrAssignment_IsNotFound_AndStaysAsItWas()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var demoPosition = await PositionAsync(demo, await UnitAsync(demo, "PV"), "CAI");
        var demoAssignment = await AssignAsync(demo, demoPosition, await UserAsync(demo, "Marie Joseph"));
        var acmeUser = await UserAsync(acme, "Jean Pierre");
        var before = await StoredAsync(demo);

        using var start = await acme.SendAsync(HttpMethod.Post, $"{Positions}/{demoPosition}/assignments", TestUser.Admin(), new { userId = acmeUser.Value, kind = "primary" });
        using var end = await acme.SendAsync(HttpMethod.Post, $"{Assignments}/{demoAssignment}/end", TestUser.Admin());

        Assert.Equal("organization.position.not_found", (await ReadProblemAsync(start, 404)).GetProperty("code").GetString());
        Assert.Equal("organization.assignment.not_found", (await ReadProblemAsync(end, 404)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(demo));
    }

    [Fact]
    public async Task AnInvalidRequest_Gets400_AndChangesNothing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var cashier = await PositionAsync(host, await UnitAsync(host, "PV"), "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, cashier, marie, kind: "acting", startsAt: "2025-01-06T08:00:00-05:00");
        var start = $"{Positions}/{cashier}/assignments";
        var before = await StoredAsync(host);

        using var missing = await host.SendAsync(HttpMethod.Post, start, TestUser.Admin(), new { });
        using var badKind = await host.SendAsync(HttpMethod.Post, start, TestUser.Admin(), new { userId = marie.Value, kind = "interim" });
        using var noOffset = await host.SendAsync(HttpMethod.Post, start, TestUser.Admin(), new { userId = marie.Value, kind = "primary", startsAt = "2026-12-14T08:00:00" });
        using var dayAlone = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{assignment}/end", TestUser.Admin(), new { endsAt = "2026-12-14" });
        using var endFirst = await host.SendAsync(
            HttpMethod.Post, start, TestUser.Admin(), new { userId = marie.Value, kind = "primary", startsAt = "2027-01-01T00:00:00Z", endsAt = "2026-12-31T18:00:00-05:00" });
        using var endBeforeStart = await host.SendAsync(HttpMethod.Post, $"{Assignments}/{assignment}/end", TestUser.Admin(), new { endsAt = "2025-01-06T08:00:00-05:00" });
        using var badId = await host.SendAsync(HttpMethod.Post, $"{Assignments}/not-an-id/end", TestUser.Admin());

        var problem = await ReadProblemAsync(missing, 400);
        Assert.Equal("validation.failed", problem.GetProperty("code").GetString());
        Assert.Equal(
            [("kind", "validation.required"), ("userId", "validation.required")],
            problem.GetProperty("errors").EnumerateObject().Select(field => (field.Name, Assert.Single(field.Value.EnumerateArray()).GetString())).Order());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badKind, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(noOffset, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(dayAlone, 400)).GetProperty("code").GetString());
        Assert.Equal("organization.assignment.end_not_after_start", (await ReadProblemAsync(endFirst, 400)).GetProperty("code").GetString());
        Assert.Equal("organization.assignment.end_not_after_start", (await ReadProblemAsync(endBeforeStart, 400)).GetProperty("code").GetString());
        Assert.Equal("http.bad_request", (await ReadProblemAsync(badId, 400)).GetProperty("code").GetString());
        Assert.Equal(before, await StoredAsync(host));
    }

    [Fact]
    public async Task TwoPrimaryAssignmentsAtOnce_ForOneUser_OneGets409_AndTheyNeverOverlap()
    {
        // Each is fine alone; together the user would hold two primary assignments. The structure lock serializes them, so the second sees the first.
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");

        for (var round = 0; round < 5; round++)
        {
            var user = await UserAsync(host, $"Utilisateur {round}");
            var starts = await Task.WhenAll(
                host.SendAsync(HttpMethod.Post, $"{Positions}/{cashier}/assignments", TestUser.Admin(), new { userId = user.Value, kind = "primary" }),
                host.SendAsync(HttpMethod.Post, $"{Positions}/{teller}/assignments", TestUser.Admin(), new { userId = user.Value, kind = "primary" }));

            try
            {
                Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], starts.Select(start => start.StatusCode).Order());
                var refused = Assert.Single(starts, start => start.StatusCode == HttpStatusCode.Conflict);
                Assert.Equal("organization.assignment.primary_exists", (await ReadJsonAsync(refused)).GetProperty("code").GetString());
            }
            finally
            {
                foreach (var start in starts)
                {
                    start.Dispose();
                }
            }
        }

        Assert.All((await StoredAsync(host)).GroupBy(assignment => assignment.UserId), assignments => Assert.Single(assignments));
    }

    [Fact]
    public async Task TheDatabase_RefusesTwoPrimaryAssignmentsWithNoEnd_AndASecondHoldingWithNoEnd_EvenWithoutTheLock()
    {
        // A writer that skipped the structure lock: the deferred exclusion constraints still refuse what always overlaps.
        await using var host = await ApiHost.StartAsync(roles);
        var branch = await UnitAsync(host, "PV");
        var cashier = await PositionAsync(host, branch, "CAI");
        var teller = await PositionAsync(host, branch, "GUI");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, cashier, marie);

        string Insert(PositionId position, string kind, string? endsAt) =>
            $"INSERT INTO organization.assignments (id, tenant_id, position_id, user_id, kind, starts_at, ends_at) " +
            $"VALUES ('{Guid.CreateVersion7()}', '{host.TenantId}', '{position}', '{marie}', '{kind}', now(), {(endsAt is null ? "NULL" : $"'{endsAt}'")})";

        var secondPrimary = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => PostgresFixture.ExecuteAsync(host.Database.Superuser, Insert(teller, "Primary", endsAt: null), Ct));
        var secondHolding = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => PostgresFixture.ExecuteAsync(host.Database.Superuser, Insert(cashier, "Acting", endsAt: null), Ct));
        Assert.Equal(("ex_assignments_one_open_primary", "ex_assignments_one_open_holding"), (secondPrimary.ConstraintName, secondHolding.ConstraintName));

        // An end lets them in: the structure lock alone decides whether periods with an end overlap.
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, Insert(teller, "Primary", endsAt: "2099-01-01T00:00:00Z"), Ct);
        Assert.Equal(2, (await StoredAsync(host)).Count);
    }

    private static IEnumerable<(HttpMethod Method, string Path, object? Body)> Writes(PositionId position, AssignmentId assignment, UserId user) =>
    [
        (HttpMethod.Post, $"{Positions}/{position}/assignments", new { userId = user.Value, kind = "acting" }),
        (HttpMethod.Post, $"{Assignments}/{assignment}/end", null),
    ];

    /// <summary>
    /// A user of the host's tenant, saved as a first sign-in saves them (D3), with the address given if any, and deactivated in the database
    /// if asked: nothing deactivates one yet (D5).
    /// </summary>
    internal static async Task<UserId> UserAsync(ApiHost host, string name, bool deactivated = false, string? email = null)
    {
        var user = User.SignInFirstTime("https://keycloak.test/realms/sgc", Guid.NewGuid().ToString(), email, name, TimeProvider.System.GetUtcNow());
        await host.TrackAsync(async () =>
        {
            await using var scope = host.CreateScope(host.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.Add(user);
            await identity.SaveChangesAsync(Ct);
        });

        if (deactivated)
        {
            await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{user.Id}'", Ct);
        }

        return user.Id;
    }

    internal static async Task<AssignmentId> AssignAsync(
        ApiHost host, PositionId position, UserId user, string kind = "primary", string? startsAt = null, string? endsAt = null, bool replacePrimary = false)
    {
        using var response = await host.SendAsync(
            HttpMethod.Post, $"{Positions}/{position}/assignments", TestUser.Admin(), new { userId = user.Value, kind, startsAt, endsAt, replacePrimary });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return AssignmentId.From((await ReadJsonAsync(response)).GetProperty("id").GetGuid());
    }

    // Every tenant's assignments, read past row-level security, in a stable order.
    private static async Task<List<StoredAssignment>> StoredAsync(ApiHost host) =>
        await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            "SELECT id, position_id, user_id, kind, starts_at, ends_at, tenant_id FROM organization.assignments ORDER BY id",
            reader => new StoredAssignment(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetGuid(2),
                reader.GetString(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                reader.GetGuid(6)),
            Ct);

    private sealed record StoredAssignment(Guid Id, Guid PositionId, Guid UserId, string Kind, DateTimeOffset StartsAt, DateTimeOffset? EndsAt, Guid TenantId);
}
