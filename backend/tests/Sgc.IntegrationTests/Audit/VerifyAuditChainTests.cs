using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Audit;

/// <summary>
/// <c>GET /api/v1/audit/verify</c> (task F3, ADR-0014) against a real Postgres: a chain saved through the module verifies after the round trip
/// through <c>jsonb</c>, <c>timestamptz</c> and <c>inet</c>, and each way of changing it behind the application's back is found at its first broken link.
/// </summary>
public sealed class VerifyAuditChainTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string Path = "/api/v1/audit/verify";

    private static readonly DateTimeOffset _at = new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEmptyChain_IsIntact()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var result = await VerifyAsync(host);

        Assert.True(result.RootElement.GetProperty("intact").GetBoolean());
        Assert.Equal(0, result.RootElement.GetProperty("verifiedEntries").GetInt64());
        Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("head").ValueKind);
        Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("brokenLink").ValueKind);
    }

    [Fact]
    public async Task AChainSavedThroughTheModule_IsIntact_AfterPostgresStoredIt()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(host, host.TenantId);

        using var result = await VerifyAsync(host);

        // The details' keys and spacing, an instant finer than a microsecond, an IPv6 zone: what Postgres changes doesn't change the hash.
        Assert.True(result.RootElement.GetProperty("intact").GetBoolean());
        Assert.Equal(entries.Count, result.RootElement.GetProperty("verifiedEntries").GetInt64());
        AssertHead(result, entries[^1]);
    }

    [Theory]
    [InlineData("11")]
    [InlineData("10.0000000000000001")] // jsonb keeps every digit, but a double reads it as 10
    [InlineData("1e400")] // beyond a double
    public async Task AnEditedEntry_BreaksItsOwnHash(string count)
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(host, host.TenantId);

        await ChangeBehindTheApplicationsBackAsync(
            host, $"UPDATE audit.entries SET data = jsonb_set(data, '{{count}}', '{count}') WHERE id = '{entries[1].Id}'");

        using var result = await VerifyAsync(host);
        AssertBroken(result, seq: 2, "hash_mismatch");
        Assert.Equal(1, result.RootElement.GetProperty("verifiedEntries").GetInt64());
        AssertHead(result, entries[0]);
    }

    [Theory]
    [InlineData("id = '00000000-0000-0000-0000-000000000000'")] // no id type accepts the nil UUID
    [InlineData("actor_user_id = '00000000-0000-0000-0000-000000000000'")]
    [InlineData("occurred_at = '10000-01-01T00:00:00Z'")] // timestamptz holds it, DateTimeOffset doesn't
    [InlineData("ip = set_masklen(ip, 64)")] // the same address with a netmask, which Npgsql would read as the address alone
    [InlineData("data = (repeat('{\"a\":', 70) || '1' || repeat('}', 70))::jsonb")] // deeper than a fact's details can be (64 levels)
    public async Task AnEntryEditedIntoWhatCantBeRead_BreaksTheChainThere(string set)
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(host, host.TenantId);

        await ChangeBehindTheApplicationsBackAsync(host, $"UPDATE audit.entries SET {set} WHERE id = '{entries[1].Id}'");

        using var result = await VerifyAsync(host);
        AssertBroken(result, seq: 2, "hash_mismatch");
        Assert.Equal(1, result.RootElement.GetProperty("verifiedEntries").GetInt64());
        AssertHead(result, entries[0]);
    }

    [Fact]
    public async Task AnEditedEntryWhoseHashWasComputedAgain_BreaksTheNextLink()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(host, host.TenantId);
        var original = entries[1];
        var forged = AuditEntry.Chain(
            new AuditLink(entries[0].Seq, entries[0].Hash), original.Id, host.TenantId, original.OccurredAt, original.RecordedAt, "tenancy.branding.viewed",
            original.Data, original.ActorUserId, original.ActorDisplay, original.OnBehalfOfUserId, original.SubjectType, original.SubjectId,
            original.SubjectDisplay, original.Ip, original.UserAgent, original.CorrelationId);

        await ChangeBehindTheApplicationsBackAsync(
            host, $"UPDATE audit.entries SET action = '{forged.Action}', hash = '\\x{Convert.ToHexStringLower(forged.Hash)}' WHERE id = '{original.Id}'");

        using var result = await VerifyAsync(host);
        AssertBroken(result, seq: 3, "prev_hash_mismatch");
        Assert.Equal(2, result.RootElement.GetProperty("verifiedEntries").GetInt64());
    }

    [Fact]
    public async Task ADeletedEntry_LeavesAGap()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var entries = await AppendAsync(host, host.TenantId);

        await ChangeBehindTheApplicationsBackAsync(host, $"DELETE FROM audit.entries WHERE id = '{entries[1].Id}'");

        using var result = await VerifyAsync(host);
        AssertBroken(result, seq: 3, "seq_gap");
    }

    [Fact]
    public async Task AnotherTenantsBrokenChain_DoesntShow()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var other = TenantId.New();
        var theirs = await AppendAsync(host, other);
        await ChangeBehindTheApplicationsBackAsync(host, $"DELETE FROM audit.entries WHERE id = '{theirs[0].Id}'");
        var ours = await AppendAsync(host, host.TenantId);

        using var result = await VerifyAsync(host);

        Assert.True(result.RootElement.GetProperty("intact").GetBoolean());
        Assert.Equal(ours.Count, result.RootElement.GetProperty("verifiedEntries").GetInt64());
        AssertHead(result, ours[^1]);
    }

    [Fact]
    public async Task Verifying_TakesTheVerifyPermission()
    {
        await using var host = await ApiHost.StartAsync(roles);

        using var reader = await host.SendAsync(HttpMethod.Get, Path, TestUser.Reader());
        using var anonymous = await host.SendAsync(HttpMethod.Get, Path, user: null);

        Assert.Equal(HttpStatusCode.Forbidden, reader.StatusCode);
        using var problem = JsonDocument.Parse(await reader.Content.ReadAsStringAsync(Ct));
        Assert.Equal("authorization.permission_missing", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    // Three entries, as the appender (F2) will save them: through the module's context, as sgc_app, in the tenant's scope.
    private static async Task<List<AuditEntry>> AppendAsync(ApiHost host, TenantId tenant)
    {
        var first = AuditEntry.Chain(
            null, AuditEntryId.New(), tenant, _at.AddTicks(1_234_567), _at.AddSeconds(1).AddTicks(3), "identity.user.signed_in", """{"firstSignIn":true}""",
            actorUserId: UserId.New(), actorDisplay: "Marie-Ange Pierre-Louis", ip: IPAddress.Parse("203.0.113.7"), userAgent: "curl/8.11.1",
            correlationId: "4bf92f3577b34da6a3ce929d0e0e4736");
        var second = AuditEntry.Chain(
            new AuditLink(first.Seq, first.Hash), AuditEntryId.New(), tenant, new DateTimeOffset(2026, 12, 9, 11, 0, 0, TimeSpan.FromHours(-5)).AddTicks(9_999_999),
            _at.AddMinutes(31), "tenancy.branding.changed",
            """
            { "name": "Règleman \"Ti Jan\" 📄", "count": 10, "rate": 1.50, "big": 1e21, "zero": -0,
              "after": { "z": null, "a": [true, false, {}] }, "\u20ac": "euro", "\ud83d\ude00": "grinning face", "\ufb33": "dalet with dagesh" }
            """,
            subjectType: "tenant", subjectId: tenant.ToString(), subjectDisplay: "Banque Acme", ip: IPAddress.Parse("fe80::1%3"));
        var third = AuditEntry.Chain(
            new AuditLink(second.Seq, second.Hash), AuditEntryId.New(), tenant, _at.AddHours(1), _at.AddHours(1), "documents.review.reminded", "{}",
            ip: IPAddress.Parse("::ffff:192.0.2.1"));

        await using var scope = host.CreateScope(tenant);
        var audit = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        audit.Entries.AddRange(first, second, third);
        await audit.SaveChangesAsync(Ct);
        return [first, second, third];
    }

    // As the database's superuser, who can turn off the append-only trigger (F1): what the chain exists to reveal.
    private static Task ChangeBehindTheApplicationsBackAsync(ApiHost host, string sql) =>
        PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            $"""
            ALTER TABLE audit.entries DISABLE TRIGGER entries_append_only;
            {sql};
            ALTER TABLE audit.entries ENABLE TRIGGER entries_append_only;
            """,
            Ct);

    private static async Task<JsonDocument> VerifyAsync(ApiHost host)
    {
        using var response = await host.SendAsync(HttpMethod.Get, Path, TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    private static void AssertBroken(JsonDocument result, long seq, string problem)
    {
        Assert.False(result.RootElement.GetProperty("intact").GetBoolean());
        var broken = result.RootElement.GetProperty("brokenLink");
        Assert.Equal((seq, problem), (broken.GetProperty("seq").GetInt64(), broken.GetProperty("problem").GetString()));
    }

    private static void AssertHead(JsonDocument result, AuditEntry entry)
    {
        var head = result.RootElement.GetProperty("head");
        Assert.Equal((entry.Seq, Convert.ToHexStringLower(entry.Hash)), (head.GetProperty("seq").GetInt64(), head.GetProperty("hash").GetString()));
    }
}
