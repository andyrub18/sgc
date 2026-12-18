using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Organization.PositionsTests;
using static Sgc.IntegrationTests.Organization.UnitChecksTests;

namespace Sgc.IntegrationTests.Audit;

/// <summary>
/// <c>GET /api/v1/audit/entries</c> (task F4, ADR-0014) against a real Postgres: the tenant's log newest entry first, a keyset page at a time,
/// filtered by action and by when it happened, and a 409 rather than a page when an entry was changed into what can't be read.
/// </summary>
public sealed class ListAuditEntriesTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Path = "/api/v1/audit/entries";

    private static readonly DateTimeOffset _at = new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheLog_ListsItsEntriesNewestFirst_WithWhatEachOneRecords()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var actor = UserId.New();
        var principal = UserId.New();
        var entries = await AppendAsync(
            host,
            host.TenantId,
            (previous, id, tenant) => AuditEntry.Chain(
                previous, id, tenant, _at.AddTicks(1_234_567), _at.AddSeconds(2), "tenancy.branding.changed",
                """{ "after": { "displayName": "Banque Acme" }, "count": 10 }""", actor, "Marie-Ange Pierre-Louis", principal, "tenant",
                host.TenantId.ToString(), "Banque Acme", IPAddress.Parse("203.0.113.7"), "curl/8.11.1", "4bf92f3577b34da6a3ce929d0e0e4736"),
            (previous, id, tenant) => AuditEntry.Chain(previous, id, tenant, _at.AddMinutes(1), _at.AddMinutes(1), "documents.review.reminded", "{}"));

        using var page = await ListAsync(host, string.Empty);

        Assert.Equal([2L, 1L], Seqs(page));
        Assert.Equal(JsonValueKind.Null, page.RootElement.GetProperty("nextCursor").ValueKind);

        // Each column of the entry but its tenant and its hashes, which are the chain's (verify).
        var full = page.RootElement.GetProperty("items")[1];
        var stored = entries[0];
        Assert.Equal(
            [
                "seq", "id", "occurredAt", "recordedAt", "action", "actorUserId", "actorDisplay", "onBehalfOfUserId", "subjectType", "subjectId",
                "subjectDisplay", "data", "ip", "userAgent", "correlationId",
            ],
            full.EnumerateObject().Select(member => member.Name));
        Assert.Equal(1, full.GetProperty("seq").GetInt64());
        Assert.Equal(stored.Id.ToString(), full.GetProperty("id").GetString());
        Assert.Equal(stored.OccurredAt, full.GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(_at.AddTicks(1_234_560), full.GetProperty("occurredAt").GetDateTimeOffset()); // to the microsecond, as Postgres keeps it
        Assert.Equal(_at.AddSeconds(2), full.GetProperty("recordedAt").GetDateTimeOffset());
        Assert.Equal("tenancy.branding.changed", full.GetProperty("action").GetString());
        Assert.Equal(actor.ToString(), full.GetProperty("actorUserId").GetString());
        Assert.Equal("Marie-Ange Pierre-Louis", full.GetProperty("actorDisplay").GetString());
        Assert.Equal(principal.ToString(), full.GetProperty("onBehalfOfUserId").GetString());
        Assert.Equal("tenant", full.GetProperty("subjectType").GetString());
        Assert.Equal(host.TenantId.ToString(), full.GetProperty("subjectId").GetString());
        Assert.Equal("Banque Acme", full.GetProperty("subjectDisplay").GetString());
        Assert.Equal("Banque Acme", full.GetProperty("data").GetProperty("after").GetProperty("displayName").GetString());
        Assert.Equal(10, full.GetProperty("data").GetProperty("count").GetInt32());
        Assert.Equal("203.0.113.7", full.GetProperty("ip").GetString());
        Assert.Equal("curl/8.11.1", full.GetProperty("userAgent").GetString());
        Assert.Equal("4bf92f3577b34da6a3ce929d0e0e4736", full.GetProperty("correlationId").GetString());

        // What an entry doesn't record is null, and its details an empty object.
        var bare = page.RootElement.GetProperty("items")[0];
        foreach (var member in new[] { "actorUserId", "actorDisplay", "onBehalfOfUserId", "subjectType", "subjectId", "subjectDisplay", "ip", "userAgent", "correlationId" })
        {
            Assert.Equal(JsonValueKind.Null, bare.GetProperty(member).ValueKind);
        }

        Assert.Equal(JsonValueKind.Object, bare.GetProperty("data").ValueKind);
        Assert.Empty(bare.GetProperty("data").EnumerateObject());
    }

    [Theory]
    [InlineData(5, 2, new[] { 2, 2, 1 })]
    [InlineData(4, 2, new[] { 2, 2 })] // the last page is full, and still the last
    [InlineData(3, 100, new[] { 3 })]
    public async Task Paging_ReadsEachEntryOnce_NewestFirst_AndEndsWithoutACursor(int count, int pageSize, int[] pageCounts)
    {
        await using var host = await ApiHost.StartAsync(roles);
        await AppendAsync(host, host.TenantId, Actions(count, "identity.user.signed_in"));

        var pages = await ReadEveryPageAsync(host, $"pageSize={pageSize}");

        Assert.Equal(pageCounts, pages.Select(page => page.Count));
        Assert.Equal(Enumerable.Range(1, count).Reverse().Select(seq => (long)seq), pages.SelectMany(seqs => seqs));
    }

    [Fact]
    public async Task APage_HoldsFiftyEntries_WhenTheRequestDoesntSay()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await AppendAsync(host, host.TenantId, Actions(51, "identity.user.signed_in"));

        using var page = await ListAsync(host, string.Empty);

        Assert.Equal(Enumerable.Range(2, 50).Reverse().Select(seq => (long)seq), Seqs(page));
        Assert.Equal("2", page.RootElement.GetProperty("nextCursor").GetString());
    }

    [Fact]
    public async Task AnEntryAppendedBetweenTwoPages_DoesntShiftTheNextPage()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(host, host.TenantId, Actions(4, "identity.user.signed_in"));

        using var first = await ListAsync(host, "pageSize=2");
        await AppendAsync(host, host.TenantId, entries[^1], Actions(1, "identity.user.signed_out"));
        using var second = await ListAsync(host, $"pageSize=2&cursor={first.RootElement.GetProperty("nextCursor").GetString()}");

        Assert.Equal([4L, 3L], Seqs(first));
        Assert.Equal([2L, 1L], Seqs(second));
    }

    [Fact]
    public async Task Action_KeepsTheEntriesWithAnyOfTheActions()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await AppendAsync(
            host, host.TenantId, Actions("identity.user.signed_in", "tenancy.branding.changed", "identity.user.signed_out", "identity.user.signed_in"));

        using var signIns = await ListAsync(host, "action=identity.user.signed_in");
        using var either = await ListAsync(host, "action=identity.user.signed_in&action=identity.user.signed_out");
        using var none = await ListAsync(host, "action=identity.user");

        Assert.Equal([4L, 1L], Seqs(signIns));
        Assert.Equal([4L, 3L, 1L], Seqs(either));
        Assert.Empty(Seqs(none)); // an exact match, not a prefix
    }

    [Fact]
    public async Task FromAndTo_KeepTheEntriesFromFromIncluded_ToToExcluded()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await AppendAsync(host, host.TenantId, At(_at, _at.AddHours(1), _at.AddHours(2), _at.AddHours(3)));

        using var between = await ListAsync(host, $"from={Iso(_at.AddHours(1))}&to={Iso(_at.AddHours(3))}");
        using var fromOnly = await ListAsync(host, $"from={Iso(_at.AddHours(2))}");
        using var toOnly = await ListAsync(host, $"to={Iso(_at.AddHours(1))}");

        // The same bounds, five hours behind UTC.
        using var elsewhere = await ListAsync(host, "from=2026-12-09T11:30:00-05:00&to=2026-12-09T13:30:00-05:00");

        Assert.Equal([3L, 2L], Seqs(between));
        Assert.Equal([4L, 3L], Seqs(fromOnly));
        Assert.Equal([1L], Seqs(toOnly));
        Assert.Equal([3L, 2L], Seqs(elsewhere));
    }

    [Fact]
    public async Task ABoundFinerThanAMicrosecond_KeepsItsMeaning()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await AppendAsync(host, host.TenantId, At(_at.AddTicks(10)));

        // The entry happened at 15:30:00.000001, and Postgres keeps no finer digit: it's before 15:30:00.0000011, and not at or after it.
        using var after = await ListAsync(host, "from=2026-12-09T15:30:00.0000011Z");
        using var before = await ListAsync(host, "to=2026-12-09T15:30:00.0000011Z");
        using var atIt = await ListAsync(host, "from=2026-12-09T15:30:00.000001Z&to=2026-12-09T15:30:00.0000011Z");

        Assert.Empty(Seqs(after));
        Assert.Equal([1L], Seqs(before));
        Assert.Equal([1L], Seqs(atIt));
    }

    [Fact]
    public async Task Filters_CombineWithPaging()
    {
        await using var host = await ApiHost.StartAsync(roles);
        await AppendAsync(
            host,
            host.TenantId,
            Entries(
                ("identity.user.signed_in", _at),
                ("identity.user.signed_in", _at.AddHours(1)),
                ("tenancy.branding.changed", _at.AddHours(2)),
                ("identity.user.signed_in", _at.AddHours(3)),
                ("identity.user.signed_in", _at.AddHours(4)),
                ("identity.user.signed_in", _at.AddHours(5))));

        var pages = await ReadEveryPageAsync(host, $"pageSize=2&action=identity.user.signed_in&from={Iso(_at.AddHours(1))}&to={Iso(_at.AddHours(5))}");

        Assert.Equal([[5L, 4L], [2L]], pages);
    }

    [Fact]
    public async Task AnEmptyLog_IsAnEmptyLastPage()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var page = await ListAsync(host, string.Empty);

        Assert.Empty(Seqs(page));
        Assert.Equal(JsonValueKind.Null, page.RootElement.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task AnotherTenantsEntries_DontShow()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var theirs = await AppendAsync(host, TenantId.New(), Actions(3, "identity.user.signed_in"));
        var ours = await AppendAsync(host, host.TenantId, Actions(2, "identity.user.signed_in"));

        using var page = await ListAsync(host, "cursor=4"); // a cursor beyond our log, which only another tenant's reaches

        Assert.Equal(ours.Select(entry => entry.Id.ToString()).Reverse(), Ids(page));
        Assert.DoesNotContain(Ids(page), id => theirs.Any(entry => entry.Id.ToString() == id));
    }

    [Fact]
    public async Task Listing_TakesTheReadPermission_AndTheCsrfHeader()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var reader = await host.SendAsync(HttpMethod.Get, Path, TestUser.Reader());
        using var anonymous = await host.SendAsync(HttpMethod.Get, Path, user: null);
        using var withoutCsrf = await host.SendAsync(HttpMethod.Get, Path, TestUser.Admin(), csrf: false);

        Assert.Equal(HttpStatusCode.Forbidden, reader.StatusCode);
        Assert.Equal("authorization.permission_missing", await CodeAsync(reader));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, withoutCsrf.StatusCode);
        Assert.Equal("csrf.header_missing", await CodeAsync(withoutCsrf));
    }

    // Entries belong to no org unit: audit.read and audit.verify have Tenant reach (ADR-0028), so an Auditor assigned on a unit, even with its
    // sub-units, neither reads the log nor verifies its chain, and the same role at Tenant scope does both (Phase 1 task C7).
    [Fact]
    public async Task ARoleAssignedOnAUnit_NeitherReadsNorVerifiesTheLog_ButAtTenantScopeDoesBoth()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var unit = await UnitAsync(host, "AUD");
        var onUnit = await ManagerAsync(host, unit, includeSubUnits: true, AuditPermissions.Read, AuditPermissions.Verify);
        var onTenant = await ManagerAsync(host, unit: null, includeSubUnits: false, AuditPermissions.Read, AuditPermissions.Verify);

        foreach (var path in (string[])[Path, "/api/v1/audit/verify"])
        {
            using var refused = await host.SendAsync(HttpMethod.Get, path, onUnit);
            using var allowed = await host.SendAsync(HttpMethod.Get, path, onTenant);

            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("authorization.permission_missing", await CodeAsync(refused));
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
    }

    [Fact]
    public async Task AnInvalidRequest_Is400_WithEachFieldsCode()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(
            HttpMethod.Get, $"{Path}?pageSize=101&cursor=abc&action=identity.user.signed_in&action=&from=2026-12-09&to=2026-12-09T15:30:00", TestUser.Admin());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("validation.failed", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["pageSize"] = "validation.range",
                ["cursor"] = "validation.format",
                ["action[1]"] = "validation.required",
                ["from"] = "validation.format",
                ["to"] = "validation.format",
            },
            problem.RootElement.GetProperty("errors").EnumerateObject()
                .ToDictionary(field => field.Name, field => Assert.Single(field.Value.EnumerateArray()).GetString()!));
    }

    [Fact]
    public async Task APageSizeThatIsntANumber_Is400_BeforeValidation()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var response = await host.SendAsync(HttpMethod.Get, $"{Path}?pageSize=ten", TestUser.Admin());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("http.bad_request", await CodeAsync(response));
    }

    [Theory]
    [InlineData("UPDATE audit.entries SET id = '00000000-0000-0000-0000-000000000000' WHERE id = '@id'")]
    [InlineData("UPDATE audit.entries SET actor_user_id = '00000000-0000-0000-0000-000000000000' WHERE id = '@id'")]
    [InlineData("UPDATE audit.entries SET occurred_at = '10000-01-01T00:00:00Z' WHERE id = '@id'")]
    [InlineData("UPDATE audit.entries SET ip = set_masklen(ip, 64) WHERE id = '@id'")]
    [InlineData("UPDATE audit.entries SET data = (repeat('{\"a\":', 70) || '1' || repeat('}', 70))::jsonb WHERE id = '@id'")] // deeper than a fact's details can be
    [InlineData("ALTER TABLE audit.entries DROP CONSTRAINT ck_entries_data; UPDATE audit.entries SET data = '[1]' WHERE id = '@id'")]
    [InlineData("ALTER TABLE audit.entries DROP CONSTRAINT ck_entries_data; UPDATE audit.entries SET data = 'null' WHERE id = '@id'")]
    public async Task AnEntryChangedIntoWhatCantBeRead_Is409_OnThePagesThatReadIt(string change)
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(
            host,
            host.TenantId,
            (previous, id, tenant) => AuditEntry.Chain(previous, id, tenant, _at, _at, "identity.user.signed_in", "{}"),
            (previous, id, tenant) => AuditEntry.Chain(
                previous, id, tenant, _at, _at, "identity.user.signed_in", "{}", actorUserId: UserId.New(), ip: IPAddress.Parse("2001:db8::1")),
            (previous, id, tenant) => AuditEntry.Chain(previous, id, tenant, _at, _at, "identity.user.signed_in", "{}"));

        await PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            $"""
            ALTER TABLE audit.entries DISABLE TRIGGER entries_append_only;
            {change.Replace("@id", entries[1].Id.ToString(), StringComparison.Ordinal)};
            ALTER TABLE audit.entries ENABLE TRIGGER entries_append_only;
            """,
            Ct);

        using var holdsIt = await host.SendAsync(HttpMethod.Get, Path, TestUser.Admin());
        using var before = await host.SendAsync(HttpMethod.Get, $"{Path}?pageSize=1", TestUser.Admin()); // reads it as the row after the page
        using var after = await ListAsync(host, "cursor=2");

        Assert.Equal(HttpStatusCode.Conflict, holdsIt.StatusCode);
        Assert.Equal("audit.entries.unreadable", await CodeAsync(holdsIt));
        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
        Assert.Equal([1L], Seqs(after));
    }

    [Fact]
    public async Task TheDeepestDetailsAnEntryHolds_AreListed()
    {
        await using var host = await ApiHost.StartAsync(roles);
        static string Nested(int depth) => string.Concat(Enumerable.Repeat("""{"a":""", depth - 1)) + "{}" + new string('}', depth - 1);

        // 64 levels, as deep as the audit log writes a fact's data (F2b); the list wraps them in three more.
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), host.TenantId, _at, _at, "identity.user.signed_in", Nested(65)));
        await AppendAsync(host, host.TenantId, (previous, id, tenant) => AuditEntry.Chain(previous, id, tenant, _at, _at, "identity.user.signed_in", Nested(64)));

        using var response = await host.SendAsync(HttpMethod.Get, Path, TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct), new JsonDocumentOptions { MaxDepth = 72 });

        var data = page.RootElement.GetProperty("items")[0].GetProperty("data");
        var depth = 1;
        while (data.TryGetProperty("a", out var inner))
        {
            data = inner;
            depth++;
        }

        Assert.Equal(64, depth);
    }

    private static async Task<JsonDocument> ListAsync(ApiHost host, string query)
    {
        using var response = await host.SendAsync(HttpMethod.Get, query.Length == 0 ? Path : $"{Path}?{query}", TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    // Follows nextCursor to the last page, and gives each page's seqs.
    private static async Task<List<List<long>>> ReadEveryPageAsync(ApiHost host, string query)
    {
        var pages = new List<List<long>>();
        string? cursor = null;
        do
        {
            using var page = await ListAsync(host, cursor is null ? query : $"{query}&cursor={cursor}");
            pages.Add(Seqs(page));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
            Assert.True(pages.Count <= 100, "The cursor never ends.");
        }
        while (cursor is not null);

        return pages;
    }

    private static List<long> Seqs(JsonDocument page) =>
        [.. page.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("seq").GetInt64())];

    private static List<string> Ids(JsonDocument page) =>
        [.. page.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!)];

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return problem.RootElement.GetProperty("code").GetString();
    }

    private static string Iso(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static Next[] Actions(int count, string action) =>
        Entries([.. Enumerable.Range(0, count).Select(i => (action, _at.AddMinutes(i)))]);

    private static Next[] Actions(params string[] actions) =>
        Entries([.. actions.Select((action, i) => (action, _at.AddMinutes(i)))]);

    private static Next[] At(params DateTimeOffset[] instants) =>
        Entries([.. instants.Select(instant => ("identity.user.signed_in", instant))]);

    private static Next[] Entries(params (string Action, DateTimeOffset OccurredAt)[] entries) =>
        [.. entries.Select(entry => (Next)((previous, id, tenant) => AuditEntry.Chain(
            previous, id, tenant, entry.OccurredAt, entry.OccurredAt.AddSeconds(1), entry.Action, "{}")))];

    private static Task<List<AuditEntry>> AppendAsync(ApiHost host, TenantId tenant, params Next[] chain) =>
        AppendAsync(host, tenant, previous: null, chain);

    // Chained one after the other and saved as the appender saves them: through the module's context, as sgc_app, in the tenant's scope.
    private static async Task<List<AuditEntry>> AppendAsync(
        ApiHost host, TenantId tenant, AuditEntry? previous, params Next[] chain)
    {
        var entries = new List<AuditEntry>();
        foreach (var next in chain)
        {
            var link = previous is null ? null : new AuditLink(previous.Seq, previous.Hash);
            previous = next(link, AuditEntryId.New(), tenant);
            entries.Add(previous);
        }

        await using var scope = host.CreateScope(tenant);
        var audit = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        audit.Entries.AddRange(entries);
        await audit.SaveChangesAsync(Ct);
        return entries;
    }

    // The tenant's next entry, after the previous link, with the id it's given.
    private delegate AuditEntry Next(AuditLink? previous, AuditEntryId id, TenantId tenant);
}
