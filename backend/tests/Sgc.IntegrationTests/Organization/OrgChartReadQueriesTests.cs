using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Sgc.IntegrationTests.Persistence;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;
using static Sgc.IntegrationTests.Organization.OrgUnitReadsTests;
using static Sgc.IntegrationTests.Organization.PositionsTests;

namespace Sgc.IntegrationTests.Organization;

/// <summary>
/// Task B5's "done when": no read of the org chart runs a query per row. Each read runs as many SQL commands for a few rows as for many,
/// the call that names the holders included, since Identity answers it in SQL too.
/// </summary>
/// <remarks>
/// Each request carries a trace of its own (<c>traceparent</c>), which its Npgsql spans share: the audit handlers of the writes that build the
/// org chart run in the writes' traces, and other tests in theirs, so only the read's own commands are counted.
/// </remarks>
public sealed class OrgChartReadQueriesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    [Fact]
    public async Task EachRead_RunsAsManySqlCommands_ForManyRowsAsForFew()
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
        await using var host = await ApiHost.StartAsync(roles);

        var bank = await UnitAsync(host, "BNK");
        var branch = await SubUnitAsync(host, bank, "PV", "Agence de Pétion-Ville");
        var cashier = await PositionAsync(host, branch, "CAI");
        var marie = await UserAsync(host, "Marie Joseph");
        var assignment = await AssignAsync(host, cashier, marie);
        await AssignAsync(host, cashier, await UserAsync(host, "Jean Pierre"), startsAt: Past, endsAt: "2025-06-30T00:00:00Z");
        string[] reads =
        [
            Units,
            $"{Units}/{branch}",
            Positions,
            $"{Positions}?unitId={bank}&includeSubUnits=true&vacant=false&search=poste",
            $"{Positions}/{cashier}",
            $"{Assignments}?userId={marie}",
            $"{Assignments}/{assignment}",
        ];

        // Once first, so that what a Host does once (loading types, caching the tenant) isn't counted.
        await CommandsAsync(host, spans, reads);
        var few = await CommandsAsync(host, spans, reads);

        for (var i = 0; i < 4; i++)
        {
            var team = await SubUnitAsync(host, branch, $"T{i}", $"Équipe {i}");
            var position = await PositionAsync(host, i % 2 == 0 ? branch : team, $"P{i}");
            await AssignAsync(host, position, await UserAsync(host, $"Titulaire {i}"));
            await AssignAsync(host, position, marie, kind: "acting", startsAt: $"202{i}-01-01T00:00:00Z", endsAt: $"202{i}-06-30T00:00:00Z");
            await AssignAsync(host, cashier, await UserAsync(host, $"Caissier {i}"), kind: i % 2 == 0 ? "acting" : "primary");
            await AssignAsync(host, cashier, await UserAsync(host, $"Futur {i}"), startsAt: Future);
        }

        // Once first again: the writes changed Organization's authz version, so the resolver reads the user's assignments once more (C5).
        await CommandsAsync(host, spans, reads);
        var many = await CommandsAsync(host, spans, reads);

        // The tenant's resolution, the resolver's three (the user's status and the two authz versions, its assignments coming from its cache),
        // at most two statements of Organization's, and one of Identity's for the holders' names.
        Assert.Equal(few, many);
        Assert.All(few, read => Assert.InRange(read.Value, 5, 7));
    }

    // A statement the request runs: not the opening of a connection, nor the tenant that each connection gets for row-level security.
    private static bool IsStatement(Activity span) =>
        span.Source.Name == "Npgsql"
        && (span.GetTagItem("db.query.text") ?? span.GetTagItem("db.statement")) is string text
        && !text.StartsWith("SELECT set_config('app.tenant_id'", StringComparison.Ordinal);

    // How many SQL statements each read runs.
    private static async Task<Dictionary<string, int>> CommandsAsync(ApiHost host, ConcurrentBag<Activity> spans, string[] reads)
    {
        var commands = new Dictionary<string, int>();
        foreach (var read in reads)
        {
            var trace = ActivityTraceId.CreateRandom();
            using var response = await host.SendAsync(
                HttpMethod.Get, read, TestUser.Reader(), headers: headers => headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            commands[read] = spans.Count(span => span.TraceId == trace && IsStatement(span));
        }

        return commands;
    }
}
