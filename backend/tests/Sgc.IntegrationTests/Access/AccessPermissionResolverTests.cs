using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Identity;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Access.RoleAssignmentsTests;
using static Sgc.IntegrationTests.Access.RolesTests;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Access;

/// <summary>
/// The Access module's permission resolver (ADR-0007, ADR-0028; Phase 1 task C5), on real role assignments and positions: what each principal,
/// scope and date gives under a fake clock, what changes the answer on the next request, and what a request costs in SQL.
/// </summary>
/// <remarks>The Host still runs Phase 0's resolver (task C7 switches): each test asks Access's resolver itself, in a scope of its own, as a request would.</remarks>
public sealed class AccessPermissionResolverTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Structure = "organization.structure.manage"; // OrgUnit

    private const string AuditRead = "audit.read"; // Tenant

    private const string OrganizationRead = "organization.read"; // EveryUser

    private enum Principal
    {
        User,
        PrimaryPosition,
        ActingPosition,
    }

    private enum Scope
    {
        Tenant,
        TheUnit,
        AncestorWithSubUnits,
        AncestorAlone,
        Sibling,
    }

    private enum Dates
    {
        Current,
        Ending,
        NotStarted,
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachPrincipal_ScopeAndDates_GiveWhatTheReachAndTheScopeSay_AsTheClockMoves()
    {
        var clock = new TestClock();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var team = await SubUnitAsync(host, branch, "CAI", "Caisse");
        var sibling = await SubUnitAsync(host, bank, "CAP", "Agence du Cap-Haïtien");
        var role = await RoleAsync(host, "Gestion", Structure, AuditRead);
        var start = clock.GetUtcNow();

        var cases = new List<(UserId User, Principal Principal, Scope Scope, Dates Dates)>();
        foreach (var principal in Enum.GetValues<Principal>())
        {
            foreach (var scope in Enum.GetValues<Scope>())
            {
                foreach (var dates in Enum.GetValues<Dates>())
                {
                    var user = await UserAsync(host, $"{principal} {scope} {dates}");
                    var principalId = user.Value;
                    if (principal != Principal.User)
                    {
                        var position = await PositionAsync(host, team, $"P{cases.Count}");
                        await AssignAsync(host, position, user, kind: principal == Principal.PrimaryPosition ? "primary" : "acting", startsAt: Past);
                        principalId = position.Value;
                    }

                    var (unit, includeSubUnits) = scope switch
                    {
                        Scope.Tenant => ((OrgUnitId?)null, false),
                        Scope.TheUnit => (team, false),
                        Scope.AncestorWithSubUnits => (branch, true),
                        Scope.AncestorAlone => (branch, false),
                        _ => (sibling, true),
                    };
                    var (from, to) = dates switch
                    {
                        Dates.Current => (start.AddDays(-1), start.AddDays(30)),
                        Dates.Ending => (start.AddDays(-1), start.AddDays(1)),
                        _ => (start.AddDays(10), (DateTimeOffset?)null),
                    };
                    await GrantAsync(host, role, principal == Principal.User ? "user" : "position", principalId, unit, includeSubUnits, Instant(from), Instant(to));
                    cases.Add((user, principal, scope, dates));
                }
            }
        }

        var teamPath = await PathAsync(host, team);

        // Now: the current and the ending role assignments give their role. Reading fills the cache.
        var read = await CheckAsync(dates => dates is not Dates.NotStarted);

        // Two days later, with no write: the ending ones have ended. The cache serves what it kept, and its dates decide.
        clock.Advance(TimeSpan.FromDays(2));
        Assert.All(await CheckAsync(dates => dates is Dates.Current), pair => Assert.Same(read[pair.Key], pair.Value));

        // Eleven days later: the ones that hadn't started have.
        clock.Advance(TimeSpan.FromDays(9));
        Assert.All(await CheckAsync(dates => dates is not Dates.Ending), pair => Assert.Same(read[pair.Key], pair.Value));

        // A grant elsewhere bumps Access's authz version: each user's assignments are read again, without the ended ones, to the same answers.
        await GrantAsync(host, role, "user", (await UserAsync(host, "Rose Célestin")).Value);
        Assert.All(await CheckAsync(dates => dates is not Dates.Ending), pair => Assert.NotSame(read[pair.Key], pair.Value));

        async Task<Dictionary<UserId, EffectiveAssignments>> CheckAsync(Func<Dates, bool> inForce)
        {
            var assignments = new Dictionary<UserId, EffectiveAssignments>();
            var wrong = new List<string>();
            foreach (var (user, principal, scope, dates) in cases)
            {
                await using var request = host.CreateScope(host.TenantId);
                var resolver = Resolver(request);
                var structure = request.ServiceProvider.GetRequiredService<PermissionCatalog>().Find(Structure)!;
                var held = inForce(dates);
                var expected = (
                    Structure: held,
                    AuditRead: held && scope is Scope.Tenant,
                    OnTheUnit: held && scope is Scope.Tenant or Scope.TheUnit or Scope.AncestorWithSubUnits,
                    OrganizationRead: true);

                var found = (await resolver.FindEffectiveAssignmentsAsync(SignedIn(user), Ct))!;
                var actual = (
                    Structure: await resolver.HasPermissionAsync(SignedIn(user), Structure, Ct),
                    AuditRead: await resolver.HasPermissionAsync(SignedIn(user), AuditRead, Ct),
                    OnTheUnit: found.HoldsOn(structure, teamPath, clock.GetUtcNow()),
                    OrganizationRead: await resolver.HasPermissionAsync(SignedIn(user), OrganizationRead, Ct));

                if (actual != expected)
                {
                    wrong.Add($"{principal}, {scope}, {dates}: expected {expected}, got {actual}");
                }

                assignments[user] = found;
            }

            Assert.Empty(wrong);
            return assignments;
        }
    }

    [Fact]
    public async Task ThroughAPosition_ARoleCounts_OnlyWhileTheUserHoldsThePosition()
    {
        var clock = new TestClock();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        var start = clock.GetUtcNow();
        var director = await PositionAsync(host, await UnitAsync(host, "DG"), "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        var jean = await UserAsync(host, "Jean Pierre");
        await AssignAsync(host, director, marie, startsAt: Past, endsAt: Instant(start.AddDays(1)));
        await AssignAsync(host, director, jean, kind: "acting", startsAt: Instant(start.AddDays(10)));
        await GrantAsync(host, await RoleAsync(host, "Audit", AuditRead), "position", director.Value, validFrom: Past);

        Assert.True(await HoldsAsync(host, marie, AuditRead));
        Assert.False(await HoldsAsync(host, jean, AuditRead));

        // Marie's assignment ends at its date, and Jean's starts at its own: no write tells the cache.
        clock.Advance(TimeSpan.FromDays(2));
        Assert.False(await HoldsAsync(host, marie, AuditRead));
        Assert.False(await HoldsAsync(host, jean, AuditRead));

        clock.Advance(TimeSpan.FromDays(9));
        Assert.False(await HoldsAsync(host, marie, AuditRead));
        Assert.True(await HoldsAsync(host, jean, AuditRead));
    }

    [Fact]
    public async Task AMovedUnit_TakesItsScopeAlong_OnTheNextRequest()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var team = await SubUnitAsync(host, branch, "CAI", "Caisse");
        var sibling = await SubUnitAsync(host, bank, "CAP", "Agence du Cap-Haïtien");
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await RoleAsync(host, "Gestion", Structure), "user", marie.Value, branch, includeSubUnits: true, validFrom: Past);
        var before = await PathAsync(host, team);
        Assert.True(await HoldsOnAsync(host, marie, Structure, before));

        // The branch moves with its team: both get new paths, which Organization's authz version covers (B6).
        await SendOkAsync(host, HttpMethod.Post, $"{Units}/{branch}/move", new { parentId = sibling.Value });

        // The scope is the branch's new path: the team's new path is within it, and its old one, which no unit has now, isn't.
        var after = await PathAsync(host, team);
        Assert.NotEqual(before, after);
        Assert.True(await HoldsOnAsync(host, marie, Structure, after));
        Assert.False(await HoldsOnAsync(host, marie, Structure, before));
    }

    [Fact]
    public async Task AnEndedAssignment_TakesThePositionsRolesAway_OnTheNextRequest()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var director = await PositionAsync(host, await UnitAsync(host, "DG"), "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, director, marie, startsAt: Past);
        await GrantAsync(host, await RoleAsync(host, "Audit", AuditRead), "position", director.Value, validFrom: Past);
        Assert.True(await HoldsAsync(host, marie, AuditRead));

        await SendOkAsync(host, HttpMethod.Post, $"{Assignments}/{assignment}/end", new { endsAt = (string?)null });

        Assert.False(await HoldsAsync(host, marie, AuditRead));
    }

    [Fact]
    public async Task ARolesChangedPermissions_AndARevokedRoleAssignment_ChangeTheAnswer_OnTheNextRequest()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var role = await RoleAsync(host, "Audit", AuditRead);
        var assignment = await GrantAsync(host, role, "user", marie.Value, validFrom: Past);
        Assert.True(await HoldsAsync(host, marie, AuditRead));
        Assert.False(await HoldsAsync(host, marie, Structure));

        await SendOkAsync(host, HttpMethod.Put, $"{Roles}/{role}", new { name = "Audit", description = "", permissions = new[] { Structure } });
        Assert.False(await HoldsAsync(host, marie, AuditRead));
        Assert.True(await HoldsAsync(host, marie, Structure));

        await RevokeAsync(host, assignment);
        Assert.False(await HoldsAsync(host, marie, Structure));
        Assert.True(await HoldsAsync(host, marie, OrganizationRead));
    }

    [Fact]
    public async Task TenantAdmin_HoldsTheWholeCatalog_AndANameOutsideTheCatalogIsNoOnes()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        await GrantAsync(host, await TenantAdminAsync(host), "user", marie.Value, validFrom: Past);

        await using var request = host.CreateScope(host.TenantId);
        var resolver = Resolver(request);
        Assert.Equal(request.ServiceProvider.GetRequiredService<PermissionCatalog>().Names, await resolver.ListPermissionsAsync(SignedIn(marie), Ct));
        Assert.False(await resolver.HasPermissionAsync(SignedIn(marie), "documents.publish", Ct));
    }

    [Fact]
    public async Task ListPermissions_ListsWhatEachCheckGrants_InTheCatalogsOrder()
    {
        // audit.read on a unit gives nothing there (ADR-0028); organization.import at Tenant scope does, through a position.
        await using var host = await ApiHost.StartAsync(roles);
        var unit = await UnitAsync(host, "DG");
        var director = await PositionAsync(host, unit, "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, director, marie, kind: "acting", startsAt: Past);
        await GrantAsync(host, await RoleAsync(host, "Gestion", Structure, AuditRead), "user", marie.Value, unit, validFrom: Past);
        await GrantAsync(host, await RoleAsync(host, "Import", "organization.import"), "position", director.Value, validFrom: Past);

        await using var request = host.CreateScope(host.TenantId);
        var resolver = Resolver(request);
        var granted = new List<string>();
        foreach (var permission in request.ServiceProvider.GetRequiredService<PermissionCatalog>().Names)
        {
            if (await resolver.HasPermissionAsync(SignedIn(marie), permission, Ct))
            {
                granted.Add(permission);
            }
        }

        Assert.Equal(granted, await resolver.ListPermissionsAsync(SignedIn(marie), Ct));
        Assert.Contains("organization.import", granted);
        Assert.Contains(Structure, granted);
        Assert.Contains(OrganizationRead, granted);
        Assert.DoesNotContain(AuditRead, granted);
    }

    [Fact]
    public async Task AUserWhoIsDeactivated_UnknownOrNotSignedIn_HoldsNothing_NotEvenTheEveryUserPermissions()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var tenantAdmin = await TenantAdminAsync(host);
        var marie = await UserAsync(host, "Marie Joseph");
        var jean = await UserAsync(host, "Jean Pierre");
        await GrantAsync(host, tenantAdmin, "user", marie.Value, validFrom: Past);
        Assert.True(await HoldsAsync(host, marie, AuditRead));
        Assert.Equal([OrganizationRead, "tenancy.branding.read"], await ListAsync(host, SignedIn(jean)));

        // The status isn't cached: no version covers it, so the next request reads it. The assignment stays (Phase 1 §1).
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{marie}'", Ct);

        Assert.Empty(await ListAsync(host, SignedIn(marie)));
        Assert.False(await HoldsAsync(host, marie, OrganizationRead));
        Assert.Empty(await ListAsync(host, SignedIn(UserId.New())));
        Assert.Empty(await ListAsync(host, new ClaimsPrincipal()));

        // The session's claims without an authentication type: not signed in.
        Assert.Empty(await ListAsync(host, new ClaimsPrincipal(new ClaimsIdentity([new Claim(SgcClaimTypes.UserId, jean.ToString())]))));
    }

    [Fact]
    public async Task AnotherTenantsRoleAssignments_GiveNothing()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var marie = await UserAsync(demo, "Marie Joseph");
        var acmeAdmin = await TenantAdminAsync(acme);

        // A row that no endpoint could write: acme's Tenant Admin given to a user of demo. Row-level security and the query filter keep it to acme.
        await PostgresFixture.ExecuteAsync(
            demo.Database.Superuser,
            $"""
            INSERT INTO access.role_assignments (id, tenant_id, role_id, principal_type, principal_id, unit_id, include_sub_units, valid_from, valid_to)
            VALUES ('{Guid.CreateVersion7()}', '{acme.TenantId}', '{acmeAdmin}', 'User', '{marie}', NULL, false, '{Past}', NULL)
            """,
            Ct);

        Assert.Equal([OrganizationRead, "tenancy.branding.read"], await ListAsync(demo, SignedIn(marie)));
    }

    [Fact]
    public async Task ARequest_ReadsTheUserAndTheTwoVersions_AndOnAMissTheAssignments_WhateverTheNumberOfChecks()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);
        await using var host = await ApiHost.StartAsync(roles);
        var unit = await UnitAsync(host, "DG");
        var director = await PositionAsync(host, unit, "DIR");
        var marie = await UserAsync(host, "Marie Joseph");
        await AssignAsync(host, director, marie, startsAt: Past);
        await GrantAsync(host, await RoleAsync(host, "Gestion", Structure), "position", director.Value, unit, validFrom: Past);
        await GrantAsync(host, await RoleAsync(host, "Audit", AuditRead), "user", marie.Value, validFrom: Past);

        // A miss: the user, the two versions, then her positions, the role assignments with their roles, and the scope units' paths.
        Assert.Equal(6, await StatementsAsync(resolver => resolver.ListPermissionsAsync(SignedIn(marie), Ct).AsTask()));

        // A hit: the user and the two versions, for one check, or for the whole catalog one permission at a time, then the list.
        IReadOnlyList<string> catalog;
        await using (var scope = host.CreateScope(host.TenantId))
        {
            catalog = scope.ServiceProvider.GetRequiredService<PermissionCatalog>().Names;
        }

        Assert.Equal(3, await StatementsAsync(resolver => resolver.ListPermissionsAsync(SignedIn(marie), Ct).AsTask()));
        Assert.Equal(3, await StatementsAsync(async resolver =>
        {
            foreach (var permission in catalog)
            {
                await resolver.HasPermissionAsync(SignedIn(marie), permission, Ct);
            }

            await resolver.ListPermissionsAsync(SignedIn(marie), Ct);
        }));

        // What one request runs, counted in a trace of its own: other tests' statements run in theirs.
        async Task<int> StatementsAsync(Func<AccessPermissionResolver, Task> check)
        {
            await using var request = host.CreateScope(host.TenantId);
            var resolver = Resolver(request);
            using var trace = new Activity("check").Start();
            await check(resolver);
            return spans.Count(span => span.TraceId == trace.TraceId && IsStatement(span));
        }
    }

    /// <summary>Access's resolver in <paramref name="scope"/>, as the Host will register it (task C7).</summary>
    internal static AccessPermissionResolver Resolver(AsyncServiceScope scope) =>
        ActivatorUtilities.CreateInstance<AccessPermissionResolver>(scope.ServiceProvider);

    /// <summary>A signed-in user, with the session's claim that names them in SGC (ADR-0006).</summary>
    internal static ClaimsPrincipal SignedIn(UserId user) => new(new ClaimsIdentity([new Claim(SgcClaimTypes.UserId, user.ToString())], "Test"));

    // A statement the request runs: not the opening of a connection, nor the tenant that each connection gets for row-level security.
    internal static bool IsStatement(Activity span) =>
        span.Source.Name == "Npgsql"
        && (span.GetTagItem("db.query.text") ?? span.GetTagItem("db.statement")) is string text
        && !text.StartsWith("SELECT set_config('app.tenant_id'", StringComparison.Ordinal);

    private static string? Instant(DateTimeOffset? instant) => instant?.ToString("O", CultureInfo.InvariantCulture);

    private static async Task<string> PathAsync(ApiHost host, OrgUnitId unit)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return (await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().FindUnitsAsync([unit], Ct))[unit].Path;
    }

    private static async Task<bool> HoldsAsync(ApiHost host, UserId user, string permission)
    {
        await using var request = host.CreateScope(host.TenantId);
        return await Resolver(request).HasPermissionAsync(SignedIn(user), permission, Ct);
    }

    private static async Task<bool> HoldsOnAsync(ApiHost host, UserId user, string permission, string unitPath)
    {
        await using var request = host.CreateScope(host.TenantId);
        var definition = request.ServiceProvider.GetRequiredService<PermissionCatalog>().Find(permission)!;
        var assignments = await Resolver(request).FindEffectiveAssignmentsAsync(SignedIn(user), Ct);
        return assignments!.HoldsOn(definition, unitPath, request.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow());
    }

    private static async Task<IReadOnlyList<string>> ListAsync(ApiHost host, ClaimsPrincipal user)
    {
        await using var request = host.CreateScope(host.TenantId);
        return await Resolver(request).ListPermissionsAsync(user, Ct);
    }
}
