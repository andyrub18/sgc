using System.Net;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Tests.Domain;

/// <summary>
/// A tenant's first five entries, with fixed values that reach every rule of the canonical form. <c>Golden/entries.jsonl</c> holds their canonical forms
/// and <c>Golden/chain.txt</c> their hashes: never change these values or those files, since entries already hashed must still verify (ADR-0014).
/// </summary>
internal static class GoldenChain
{
    public static readonly TenantId Tenant = TenantId.From(Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b"));

    private static readonly UserId _marie = UserId.From(Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-1a2b3c4d5e6f"));

    private static readonly UserId _jean = UserId.From(Guid.Parse("0193a1b2-c3d4-7e5f-8a9b-2b3c4d5e6f70"));

    /// <summary>The five entries, each chained to the one before.</summary>
    public static IReadOnlyList<AuditEntry> Entries()
    {
        var entries = new List<AuditEntry>();
        AuditLink? previous = null;
        foreach (var chain in Links)
        {
            var entry = chain(previous);
            entries.Add(entry);
            previous = new AuditLink(entry.Seq, entry.Hash);
        }

        return entries;
    }

    private static Func<AuditLink?, AuditEntry>[] Links =>
    [
        // A sign-in: an instant with another offset than UTC and a tenth of a microsecond (cut, not rounded), an IPv4 address.
        previous => AuditEntry.Chain(
            previous,
            Id("0193a1b2-c3d4-7e5f-8a9b-000000000001"),
            Tenant,
            occurredAt: new DateTimeOffset(2026, 12, 9, 10, 15, 30, TimeSpan.FromHours(-5)).AddTicks(1_234_567),
            recordedAt: new DateTimeOffset(2026, 12, 9, 15, 15, 31, TimeSpan.Zero).AddTicks(5),
            action: "identity.user.signed_in",
            data: """{"firstSignIn":true}""",
            actorUserId: _marie,
            actorDisplay: "Marie-Ange Pierre-Louis",
            subjectType: "user",
            subjectId: _marie.ToString(),
            subjectDisplay: "Marie-Ange Pierre-Louis",
            ip: IPAddress.Parse("203.0.113.7"),
            userAgent: "Mozilla/5.0 (X11; Linux x86_64; rv:146.0) Gecko/20100101 Firefox/146.0",
            correlationId: "4bf92f3577b34da6a3ce929d0e0e4736"),

        // A configuration change: before and after, accented text, an IPv6 address.
        previous => AuditEntry.Chain(
            previous,
            Id("0193a1b2-c3d4-7e5f-8a9b-000000000002"),
            Tenant,
            occurredAt: new DateTimeOffset(2026, 12, 9, 15, 20, 0, TimeSpan.Zero),
            recordedAt: new DateTimeOffset(2026, 12, 9, 15, 20, 0, TimeSpan.Zero).AddTicks(9_990),
            action: "tenancy.branding.changed",
            data: """
                  {
                    "before": { "displayName": "Organisation démo", "accentColor": "#1d4ed8" },
                    "after": { "displayName": "Banque Acme", "accentColor": "#f59e0b" }
                  }
                  """,
            actorUserId: _marie,
            actorDisplay: "Marie-Ange Pierre-Louis",
            subjectType: "tenant",
            subjectId: Tenant.ToString(),
            subjectDisplay: "Banque Acme",
            ip: IPAddress.Parse("2001:db8::1"),
            userAgent: "Mozilla/5.0 (X11; Linux x86_64; rv:146.0) Gecko/20100101 Firefox/146.0",
            correlationId: "0af7651916cd43dd8448eb211c80319c"),

        // The system itself, outside a request: every optional value empty, no details.
        previous => AuditEntry.Chain(
            previous,
            Id("0193a1b2-c3d4-7e5f-8a9b-000000000003"),
            Tenant,
            occurredAt: new DateTimeOffset(2026, 12, 10, 2, 0, 0, TimeSpan.Zero),
            recordedAt: new DateTimeOffset(2026, 12, 10, 2, 0, 0, TimeSpan.Zero),
            action: "documents.review.reminded",
            data: "{}"),

        // Text that needs escapes: quotes, a backslash, control characters, Creole, an emoji, a line separator. A delegation.
        previous => AuditEntry.Chain(
            previous,
            Id("0193a1b2-c3d4-7e5f-8a9b-000000000004"),
            Tenant,
            occurredAt: new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(-5)),
            recordedAt: new DateTimeOffset(2026, 12, 10, 14, 0, 0, 999, TimeSpan.Zero),
            action: "documents.version.approved",
            data: """{"comment":"Dakò.\nMèsi \"Ti Jan\" \\ C:\\SOP\t\u0001\u001f\u007f\u2028 📄"}""",
            actorUserId: _jean,
            actorDisplay: "Jean \"Ti Jan\" Baptiste",
            onBehalfOfUserId: _marie,
            subjectType: "document",
            subjectId: "SOP-QA-0042",
            subjectDisplay: "Règleman sou konfidansyalite ak sekirite enfòmasyon",
            ip: IPAddress.Parse("198.51.100.20"),
            userAgent: "Mozilla/5.0 (iPhone; CPU iPhone OS 18_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.2 Mobile/15E148 Safari/604.1",
            correlationId: "6e0c63257de34c92bf9efcd03927272e"),

        // Details whose keys sort differently by UTF-16 code units than by code points, nested values, and numbers that JavaScript writes its own way.
        previous => AuditEntry.Chain(
            previous,
            Id("0193a1b2-c3d4-7e5f-8a9b-000000000005"),
            Tenant,
            occurredAt: new DateTimeOffset(2026, 12, 11, 23, 59, 59, TimeSpan.FromHours(3)).AddTicks(9_999_999),
            recordedAt: new DateTimeOffset(2026, 12, 11, 21, 0, 0, TimeSpan.Zero),
            action: "acknowledgements.reading.acknowledged",
            data: """
                  {
                    "\ufb33": "U+FB33", "\ud83d\ude00": "U+1F600", "\u20ac": "U+20AC", "1": "one", "\r": "CR",
                    "numbers": [333333333.3333333, 1E30, 4.50, 2e-3, 0.000000000000000000000000001, -0, 9007199254740992, 1e21, 1e-7, -12.5],
                    "nested": { "list": [ { "z": null, "a": true }, [], {} ], "flag": false },
                    "escaped": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/"
                  }
                  """,
            actorUserId: _jean,
            actorDisplay: "Jean \"Ti Jan\" Baptiste",
            subjectType: "reading",
            subjectId: "0193a1b2-c3d4-7e5f-8a9b-3c4d5e6f7081",
            ip: IPAddress.Parse("2001:db8:85a3::8a2e:370:7334"),
            correlationId: "1f2e3d4c5b6a79881f2e3d4c5b6a7988"),
    ];

    private static AuditEntryId Id(string id) => AuditEntryId.From(Guid.Parse(id));
}
