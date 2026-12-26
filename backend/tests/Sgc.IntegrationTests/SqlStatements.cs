using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

namespace Sgc.IntegrationTests;

/// <summary>
/// Counts the SQL statements that a request runs, from Npgsql's own spans, so that a test shows that a read runs as many for many rows as for few.
/// Create it before the Host.
/// </summary>
/// <remarks>
/// Each request carries a trace of its own (<c>traceparent</c>), which its Npgsql spans share: the handlers of the writes that prepare a test
/// run in the writes' traces, and other tests in theirs, so only the read's own statements are counted.
/// </remarks>
internal sealed class SqlStatements : IDisposable
{
    private readonly ConcurrentBag<Activity> _spans = [];
    private readonly ActivityListener _listener;

    public SqlStatements()
    {
        _listener = new ActivityListener
        {
            // ASP.NET Core starts the request's span, which takes the trace of traceparent, only when something listens to it.
            ShouldListenTo = source => source.Name is "Npgsql" or "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _spans.Add,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>How many statements each of <paramref name="reads"/> runs, a <c>GET</c> that <paramref name="user"/> sends and that succeeds.</summary>
    public async Task<Dictionary<string, int>> CountAsync(ApiHost host, TestUser user, string[] reads)
    {
        var statements = new Dictionary<string, int>();
        foreach (var read in reads)
        {
            var trace = ActivityTraceId.CreateRandom();
            using var response = await host.SendAsync(
                HttpMethod.Get, read, user, headers: headers => headers.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            statements[read] = _spans.Count(span => span.TraceId == trace && IsStatement(span));
        }

        return statements;
    }

    public void Dispose() => _listener.Dispose();

    // Not the opening of a connection, nor the tenant that each connection gets for row-level security.
    private static bool IsStatement(Activity span) =>
        span.Source.Name == "Npgsql"
        && (span.GetTagItem("db.query.text") ?? span.GetTagItem("db.statement")) is string text
        && !text.StartsWith("SELECT set_config('app.tenant_id'", StringComparison.Ordinal);
}
