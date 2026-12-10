using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Tests.Domain;

/// <summary>How a new entry is chained (ADR-0014, task F3): numbered, linked and hashed, holding what Postgres will store.</summary>
public sealed class AuditEntryTests
{
    private static readonly TenantId _tenant = TenantId.New();
    private static readonly DateTimeOffset _at = new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    [Fact]
    public void TheFirstEntry_IsNumberedOne_AndLinksToThirtyTwoZeroBytes()
    {
        var entry = Entry(previous: null);

        Assert.Equal(1, entry.Seq);
        Assert.Equal(new byte[32], entry.PrevHash);
        Assert.Equal(SHA256.HashData([.. new byte[32], .. entry.CanonicalForm()]), entry.Hash);
    }

    [Fact]
    public void TheNextEntry_FollowsThePreviousOne_AndLinksToItsHash()
    {
        var first = Entry(previous: null);
        var link = new AuditLink(first.Seq, first.Hash);

        var second = Entry(link);

        Assert.Equal(2, second.Seq);
        Assert.Equal(first.Hash, second.PrevHash);
        Assert.NotSame(first.Hash, second.PrevHash);
        Assert.Equal(SHA256.HashData([.. first.Hash, .. second.CanonicalForm()]), second.Hash);
    }

    [Fact]
    public void Instants_AreKeptInUtc_CutToTheMicrosecond_AsTimestamptzStoresThem()
    {
        var entry = AuditEntry.Chain(
            null, AuditEntryId.New(), _tenant, new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.FromHours(-5)).AddTicks(1_234_567), _at.AddTicks(19), "a.b.c", "{}");

        Assert.Equal(new DateTimeOffset(2026, 12, 9, 15, 30, 0, TimeSpan.Zero).AddTicks(1_234_560), entry.OccurredAt);
        Assert.Equal(TimeSpan.Zero, entry.OccurredAt.Offset);
        Assert.Equal(_at.AddTicks(10), entry.RecordedAt);
    }

    [Fact]
    public void AnIpv6Address_LosesItsZone_WhichInetDoesntStore()
    {
        var entry = AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", "{}", ip: IPAddress.Parse("fe80::1%3"));

        Assert.Equal("fe80::1", entry.Ip?.ToString());
    }

    [Fact]
    public void TheCanonicalForm_HasEveryColumnButTheHashes_SortedByName_WithNullForWhatsEmpty()
    {
        var id = AuditEntryId.New();
        var entry = AuditEntry.Chain(null, id, _tenant, _at, _at, "a.b.c", """{ "z": 1, "a": [true] }""");

        Assert.Equal(
            $$"""{"action":"a.b.c","actor_display":null,"actor_user_id":null,"correlation_id":null,"data":{"a":[true],"z":1},"id":"{{id.Value}}","ip":null,"occurred_at":"2026-12-09T15:30:00.000000Z","on_behalf_of_user_id":null,"recorded_at":"2026-12-09T15:30:00.000000Z","seq":1,"subject_display":null,"subject_id":null,"subject_type":null,"tenant_id":"{{_tenant.Value}}","user_agent":null}""",
            Encoding.UTF8.GetString(entry.CanonicalForm()));
    }

    [Fact]
    public void TheSameDetails_WrittenDifferently_GiveTheSameHash()
    {
        var id = AuditEntryId.New();

        var compact = AuditEntry.Chain(null, id, _tenant, _at, _at, "a.b.c", """{"name":"Banque Acme","count":10}""");
        var spaced = AuditEntry.Chain(null, id, _tenant, _at, _at, "a.b.c", """{ "count" : 1.0E1, "name" : "Banque\u0020Acme" }""");

        Assert.Equal(compact.Hash, spaced.Hash);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("{")]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""{"a":"\udead"}""")]
    public void Details_ThatArentAnObjectRfc8785Accepts_AreRefused(string data)
    {
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", data));
    }

    [Fact]
    public void ANumberWithMoreDigitsThanADoubleKeeps_IsRefused_AndGoesAsAString()
    {
        // jsonb stores every digit, and the hash must cover them all: 2^53 + 1 would be hashed as 2^53.
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", """{"reference":9007199254740993}"""));

        var entry = AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", """{"reference":"9007199254740993"}""");

        Assert.Contains("\"data\":{\"reference\":\"9007199254740993\"}", Encoding.UTF8.GetString(entry.CanonicalForm()), StringComparison.Ordinal);
    }

    [Fact]
    public void AStringLongerThanItsColumn_IsRefused_SincePostgresWouldCutItsTrailingSpacesSilently()
    {
        static string Over(int maxLength) => new string('a', maxLength) + " ";
        AuditEntry Chain(string? actorDisplay = null, string? subjectType = null, string? subjectId = null, string? subjectDisplay = null,
            string? userAgent = null, string? correlationId = null, string action = "a.b.c") =>
            AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, action, "{}", actorDisplay: actorDisplay, subjectType: subjectType,
                subjectId: subjectId, subjectDisplay: subjectDisplay, userAgent: userAgent, correlationId: correlationId);

        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(action: Over(AuditEntry.ActionMaxLength)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(actorDisplay: Over(AuditEntry.ActorDisplayMaxLength)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(subjectType: Over(AuditEntry.SubjectTypeMaxLength)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(subjectId: Over(AuditEntry.SubjectIdMaxLength)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(subjectDisplay: Over(AuditEntry.SubjectDisplayMaxLength)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(userAgent: Over(AuditEntry.UserAgentMaxLength)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Chain(correlationId: Over(AuditEntry.CorrelationIdMaxLength)));

        var full = Chain(
            Over(AuditEntry.ActorDisplayMaxLength)[..^1], Over(AuditEntry.SubjectTypeMaxLength)[..^1], Over(AuditEntry.SubjectIdMaxLength)[..^1],
            Over(AuditEntry.SubjectDisplayMaxLength)[..^1], Over(AuditEntry.UserAgentMaxLength)[..^1], Over(AuditEntry.CorrelationIdMaxLength)[..^1],
            Over(AuditEntry.ActionMaxLength)[..^1]);
        Assert.Equal(AuditEntry.UserAgentMaxLength, full.UserAgent?.Length);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("2001:0DB8:0000:0000:0000:0000:0000:0001", "2001:db8::1")]
    [InlineData("2001:db8:0:1:1:1:1:1", "2001:db8:0:1:1:1:1:1")]
    [InlineData("2001:db8:0:0:1:0:0:1", "2001:db8::1:0:0:1")]
    [InlineData("::1", "::1")]
    [InlineData("::", "::")]
    [InlineData("::ffff:192.0.2.1", "::ffff:192.0.2.1")]
    public void AnAddress_IsWrittenAsDotNetWritesIt_WhichTheHashCoversForGood(string address, string expected)
    {
        var entry = AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", "{}", ip: IPAddress.Parse(address));

        Assert.Contains($"\"ip\":\"{expected}\"", Encoding.UTF8.GetString(entry.CanonicalForm()), StringComparison.Ordinal);
    }

    [Fact]
    public void ANulCharacter_IsRefused_InAStringOrTheDetails_SincePostgresRefusesIt()
    {
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", "{}", actorDisplay: "Marie\0"));
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", """{"note":"a\u0000b"}"""));
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", """{"list":[{"a\u0000":1}]}"""));
    }

    [Fact]
    public void EmptyIds_AndAnEmptyAction_AreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AuditEntry.Chain(null, default, _tenant, _at, _at, "a.b.c", "{}"));
        Assert.Throws<ArgumentOutOfRangeException>(() => AuditEntry.Chain(null, AuditEntryId.New(), default, _at, _at, "a.b.c", "{}"));
        Assert.Throws<ArgumentException>(() => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, " ", "{}"));
    }

    [Fact]
    public void AnEmptyActor_IsRefused_SinceItsRowCouldNeverBeReadBack()
    {
        // default(UserId) is what a message without its user id reads back as.
        var actor = Assert.Throws<ArgumentOutOfRangeException>(
            () => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", "{}", actorUserId: default(UserId)));
        var onBehalfOf = Assert.Throws<ArgumentOutOfRangeException>(
            () => AuditEntry.Chain(null, AuditEntryId.New(), _tenant, _at, _at, "a.b.c", "{}", actorUserId: UserId.New(), onBehalfOfUserId: default(UserId)));

        Assert.Equal(("actorUserId", "onBehalfOfUserId"), (actor.ParamName, onBehalfOf.ParamName));
    }

    [Fact]
    public void TheCanonicalForm_IsJsonWithSixteenMembers()
    {
        using var canonical = JsonDocument.Parse(Entry(previous: null).CanonicalForm());

        Assert.Equal(16, canonical.RootElement.EnumerateObject().Count());
    }

    private static AuditEntry Entry(AuditLink? previous) =>
        AuditEntry.Chain(
            previous,
            AuditEntryId.New(),
            _tenant,
            _at,
            _at.AddSeconds(1),
            "tenancy.branding.changed",
            """{"before":{"displayName":"Organisation démo"},"after":{"displayName":"Banque Acme"}}""",
            actorUserId: UserId.New(),
            actorDisplay: "Marie-Ange Pierre-Louis",
            subjectType: "tenant",
            subjectId: _tenant.ToString(),
            ip: IPAddress.Loopback,
            userAgent: "curl/8.11.1",
            correlationId: "4bf92f3577b34da6a3ce929d0e0e4736");
}
