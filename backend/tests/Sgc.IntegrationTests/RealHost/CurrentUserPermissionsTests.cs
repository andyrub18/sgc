using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Sgc.IntegrationTests.Persistence;
using Sgc.Shared.Infrastructure.Security;
using static Sgc.IntegrationTests.Access.AccessPermissionResolverTests;
using static Sgc.IntegrationTests.Identity.KeycloakSignIn;

namespace Sgc.IntegrationTests.RealHost;

/// <summary>
/// Task C5's "done when": <c>GET /bff/user</c> lists the user's permissions in one pass (Phase 0 follow-up), so it runs as many SQL statements
/// for a large catalog as for a small one, with the Access module's resolver.
/// </summary>
/// <remarks>
/// Each request carries a trace of its own (<c>traceparent</c>), which its Npgsql spans share, so only its own statements are counted.
/// </remarks>
public sealed class CurrentUserPermissionsTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const int AddedPermissions = 300;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetCurrentUser_RunsAsManySqlStatements_WhateverTheCatalogsSize()
    {
        var spans = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            // ASP.NET Core starts the request's span, which takes the trace of traceparent, only when something listens to it.
            ShouldListenTo = source => source.Name is "Npgsql" or "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var small = await MeasureAsync(addedPermissions: 0);
        var large = await MeasureAsync(AddedPermissions);

        // Tenant Admin holds the whole catalog, so the list grows with it, and the statements don't.
        Assert.Equal(small.Permissions + AddedPermissions, large.Permissions);
        Assert.Equal(small.Statements, large.Statements);

        // The tenant, the user's record and the branding, then the resolver's three, from its cache: the user's status and the two authz versions.
        Assert.Equal(6, small.Statements);

        async Task<(int Statements, int Permissions)> MeasureAsync(int addedPermissions)
        {
            await using var host = await HostFactory.StartAsync(roles, new HostFactoryOptions
            {
                ConfigureServices = services =>
                    services.AddPermissions(PermissionReach.OrgUnit, Enumerable.Range(0, addedPermissions).Select(i => $"test.resource_{i}.manage")),
            });

            // Once first, so that what a Host does once (loading types, caching the tenant, filling the cache) isn't counted.
            // The demo tenant's administrator holds Tenant Admin, the role of the demo tenant that Access's seeder created at startup (C3).
            await GetCurrentUserAsync(host, ActivityTraceId.CreateRandom());
            var trace = ActivityTraceId.CreateRandom();
            var permissions = await GetCurrentUserAsync(host, trace);
            return (spans.Count(span => span.TraceId == trace && IsStatement(span)), permissions);
        }
    }

    // How many permissions GET /bff/user lists for the administrator.
    private static async Task<int> GetCurrentUserAsync(HostFactory host, ActivityTraceId trace)
    {
        using var response = await host.SendAsync(
            HttpMethod.Get, "/bff/user", TestUser.Admin(), headers: headers => headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("permissions").GetArrayLength();
    }
}
