using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Domain;

/// <summary>
/// One fact of a tenant's audit log (ADR-0014): who did what, to what, when, and from where. Entries are appended in order and never change:
/// each one's <see cref="Hash"/> covers its content and the <see cref="PrevHash"/> of the entry before it, so editing or removing an entry breaks the chain.
/// </summary>
/// <remarks>
/// The database enforces it too (<c>audit.entries</c>, task F1): the application role may only insert and read, and a trigger refuses
/// any update, delete or truncate. Entries are appended by the module itself, from the integration events other modules publish (task F2).
/// <see cref="Chain"/> makes each new entry, and <see cref="AuditChain.VerifyAsync"/> checks the stored ones (task F3).
/// </remarks>
internal sealed class AuditEntry : ITenantOwned
{
    /// <summary>Actions are written <c>&lt;module&gt;.&lt;resource&gt;.&lt;verb&gt;</c>, such as <c>documents.version.approved</c>.</summary>
    public const int ActionMaxLength = 100;

    /// <summary>The same limit as a user's display name (<c>identity.users</c>).</summary>
    public const int ActorDisplayMaxLength = 200;

    public const int SubjectTypeMaxLength = 100;

    public const int SubjectIdMaxLength = 100;

    public const int SubjectDisplayMaxLength = 300;

    public const int UserAgentMaxLength = 512;

    public const int CorrelationIdMaxLength = 100;

    /// <summary>The length of a SHA-256 hash, in bytes.</summary>
    public const int HashLength = 32;

    // UTC with whole microseconds, as timestamptz stores it.
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'";

    // For EF Core, and for Chain.
    private AuditEntry()
    {
    }

    public AuditEntryId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The entry's position in its tenant's chain, from 1, in the order entries were appended.</summary>
    public long Seq { get; private set; }

    /// <summary>When the fact happened, from the event that reports it.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>When the entry was appended: later than <see cref="OccurredAt"/>, since events go through the outbox.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The user who did it, or <see langword="null"/> for the system itself.</summary>
    public UserId? ActorUserId { get; private set; }

    /// <summary>The actor's name when it happened, so the entry still reads the same after the user is renamed.</summary>
    public string? ActorDisplay { get; private set; }

    /// <summary>The user the actor acted for, through a delegation.</summary>
    public UserId? OnBehalfOfUserId { get; private set; }

    public string Action { get; private set; } = null!;

    /// <summary>The kind of thing it happened to, such as <c>tenant</c> or <c>document</c>.</summary>
    public string? SubjectType { get; private set; }

    /// <summary>
    /// The id of the thing it happened to. Text rather than a UUID, so that a subject that isn't an aggregate (a role name, a setting key) fits too:
    /// an entry's canonical form is hashed for good, so the column's type can't change later.
    /// </summary>
    public string? SubjectId { get; private set; }

    /// <summary>The subject's name when it happened.</summary>
    public string? SubjectDisplay { get; private set; }

    /// <summary>
    /// The fact's details as a JSON object, <c>{}</c> when there are none: the values before and after a configuration change, for example.
    /// Stored as <c>jsonb</c>, which doesn't keep the keys' order or the spacing: the hash covers a canonical form computed from the values (task F3).
    /// </summary>
    public string Data { get; private set; } = null!;

    /// <summary>The address the request came from, when a request caused it.</summary>
    public IPAddress? Ip { get; private set; }

    public string? UserAgent { get; private set; }

    /// <summary>Links the entry to the request's trace and logs.</summary>
    public string? CorrelationId { get; private set; }

    /// <summary>The <see cref="Hash"/> of the tenant's previous entry, or <see cref="HashLength"/> zero bytes for its first.</summary>
    public byte[] PrevHash { get; private set; } = null!;

    /// <summary>SHA-256 of <see cref="PrevHash"/> followed by the canonical JSON of the entry without its hash (ADR-0014).</summary>
    public byte[] Hash { get; private set; } = null!;

    /// <summary>
    /// The tenant's next entry, after <paramref name="previous"/>, or its first when that's <see langword="null"/>: numbered, linked and hashed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The entry holds what Postgres will store, so that its hash is the one <see cref="AuditChain.VerifyAsync"/> computes from the stored row:
    /// instants in UTC, cut to the microsecond (as Npgsql writes them), and an IPv6 address without its zone (which <c>inet</c> doesn't store).
    /// </para>
    /// <para>
    /// A string longer than its column (<see cref="ActionMaxLength"/> and the others, in UTF-16 code units) is refused: Postgres would cut it silently
    /// when the excess is spaces, and the stored entry would never match its hash. So is a NUL character, in a string or in the details,
    /// which Postgres refuses. Cutting strings and removing NUL characters are the appender's (ADR-0023).
    /// <paramref name="previous"/> is the tenant's last entry, which the appender reads under the append lock.
    /// <paramref name="tenantId"/> is set here, since the hash covers it; saving still refuses an entry of another tenant than the context's.
    /// </para>
    /// <para>
    /// No id is the empty UUID, the actors' included: such a row could be hashed and stored, but never read back, so verify would report it
    /// as a broken link for good (ADR-0023). A <c>UserId</c> read from a message without its property is the empty one.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">An id is empty, or a string is longer than its column.</exception>
    /// <exception cref="ArgumentException">
    /// The action is empty, a string or the details hold a NUL character, or <paramref name="data"/> isn't a JSON object that RFC 8785 accepts (no duplicate key or lone surrogate),
    /// or it holds a number with more digits than a double keeps, such as an integer beyond 2^53: carry such a value as a string.
    /// </exception>
    internal static AuditEntry Chain(
        AuditLink? previous,
        AuditEntryId id,
        TenantId tenantId,
        DateTimeOffset occurredAt,
        DateTimeOffset recordedAt,
        string action,
        string data,
        UserId? actorUserId = null,
        string? actorDisplay = null,
        UserId? onBehalfOfUserId = null,
        string? subjectType = null,
        string? subjectId = null,
        string? subjectDisplay = null,
        IPAddress? ip = null,
        string? userAgent = null,
        string? correlationId = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id.Value, Guid.Empty, nameof(id));
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId.Value, Guid.Empty, nameof(tenantId));
        NotEmpty(actorUserId, nameof(actorUserId));
        NotEmpty(onBehalfOfUserId, nameof(onBehalfOfUserId));
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        Storable(action, ActionMaxLength, nameof(action));
        Storable(actorDisplay, ActorDisplayMaxLength, nameof(actorDisplay));
        Storable(subjectType, SubjectTypeMaxLength, nameof(subjectType));
        Storable(subjectId, SubjectIdMaxLength, nameof(subjectId));
        Storable(subjectDisplay, SubjectDisplayMaxLength, nameof(subjectDisplay));
        Storable(userAgent, UserAgentMaxLength, nameof(userAgent));
        Storable(correlationId, CorrelationIdMaxLength, nameof(correlationId));
        using (ParseData(data))
        {
        }

        var entry = new AuditEntry
        {
            Id = id,
            TenantId = tenantId,
            Seq = (previous?.Seq ?? 0) + 1,
            OccurredAt = AsStored(occurredAt),
            RecordedAt = AsStored(recordedAt),
            ActorUserId = actorUserId,
            ActorDisplay = actorDisplay,
            OnBehalfOfUserId = onBehalfOfUserId,
            Action = action,
            SubjectType = subjectType,
            SubjectId = subjectId,
            SubjectDisplay = subjectDisplay,
            Data = data,
            Ip = AsStored(ip),
            UserAgent = userAgent,
            CorrelationId = correlationId,
            PrevHash = previous?.Hash.ToArray() ?? AuditChain.GenesisHash.ToArray(),
        };
        entry.Hash = AuditChain.Hash(entry.PrevHash, entry.CanonicalForm());

        // After the canonical form, which refuses a lone surrogate that reading the strings would throw on.
        using (var parsed = ParseData(data))
        {
            if (HoldsNul(parsed.RootElement))
            {
                throw new ArgumentException("An entry's data holds a NUL character, which jsonb refuses.", nameof(data));
            }
        }

        return entry;
    }

    /// <summary>
    /// The entry without its two hashes, in canonical JSON (RFC 8785, <see cref="CanonicalJson"/>), which its <see cref="Hash"/> covers.
    /// This form is hashed for good, so it never changes (golden files in Sgc.Modules.Audit.Tests):
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>one member per column but <c>prev_hash</c> and <c>hash</c>, named as the column, always present: <c>null</c> when empty;</item>
    /// <item>ids as lowercase UUID strings, <c>seq</c> as a number, <c>ip</c> as text (<c>203.0.113.7</c>, <c>2001:db8::1</c>);</item>
    /// <item>instants in UTC with exactly six decimals of a second, cut rather than rounded: <c>2026-12-09T20:30:00.123456Z</c>;</item>
    /// <item><c>data</c> as the JSON object itself, in canonical form, never as the stored text: <c>jsonb</c> keeps neither the keys' order nor the spacing.
    /// Its numbers must have no more digits than a double keeps (<see cref="CanonicalJson.ExactNumbers"/>), so that the hash covers every digit <c>jsonb</c> stores.</item>
    /// </list>
    /// </remarks>
    /// <exception cref="ArgumentException">The entry holds what the canonical form refuses, which <see cref="Chain"/> never makes.</exception>
    internal byte[] CanonicalForm()
    {
        using var data = ParseData(Data);
        var json = new CanonicalJson { ExactNumbers = true };
        json.WriteObject(
        [
            Member("id", writer => writer.WriteString(Uuid(Id.Value))),
            Member("tenant_id", writer => writer.WriteString(Uuid(TenantId.Value))),
            Member("seq", writer => writer.WriteNumber(Seq)),
            Member("occurred_at", writer => writer.WriteString(Instant(OccurredAt))),
            Member("recorded_at", writer => writer.WriteString(Instant(RecordedAt))),
            Member("actor_user_id", writer => writer.WriteString(Uuid(ActorUserId?.Value))),
            Member("actor_display", writer => writer.WriteString(ActorDisplay)),
            Member("on_behalf_of_user_id", writer => writer.WriteString(Uuid(OnBehalfOfUserId?.Value))),
            Member("action", writer => writer.WriteString(Action)),
            Member("subject_type", writer => writer.WriteString(SubjectType)),
            Member("subject_id", writer => writer.WriteString(SubjectId)),
            Member("subject_display", writer => writer.WriteString(SubjectDisplay)),
            Member("data", writer => writer.WriteValue(data.RootElement)),
            Member("ip", writer => writer.WriteString(Ip?.ToString())),
            Member("user_agent", writer => writer.WriteString(UserAgent)),
            Member("correlation_id", writer => writer.WriteString(CorrelationId)),
        ]);
        return json.ToUtf8();
    }

    // A UTF-16 length is never less than the number of characters Postgres counts, so a string within it fits.
    private static void Storable(string? value, int maxLength, string paramName)
    {
        if (value is null)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, maxLength, paramName);
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A string holds a NUL character, which Postgres refuses.", paramName);
        }
    }

    private static bool HoldsNul(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Any(member => member.Name.Contains('\0', StringComparison.Ordinal) || HoldsNul(member.Value)),
        JsonValueKind.Array => value.EnumerateArray().Any(HoldsNul),
        JsonValueKind.String => value.GetString()!.Contains('\0', StringComparison.Ordinal),
        _ => false,
    };

    private static KeyValuePair<string, Action<CanonicalJson>> Member(string name, Action<CanonicalJson> write) => KeyValuePair.Create(name, write);

    private static void NotEmpty(UserId? user, string parameter)
    {
        if (user is { Value: var value } && value == Guid.Empty)
        {
            throw new ArgumentOutOfRangeException(parameter, "A user id is never the empty UUID.");
        }
    }

    private static string Uuid(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);

    private static string? Uuid(Guid? value) => value is { } guid ? Uuid(guid) : null;

    private static string Instant(DateTimeOffset value) => value.UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture);

    /// <summary>An instant as Postgres stores it: in UTC, cut to the microsecond.</summary>
    internal static DateTimeOffset AsStored(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    // ScopeId throws on an IPv4 address, so the family is checked first.
    private static IPAddress? AsStored(IPAddress? address) =>
        address is { AddressFamily: AddressFamily.InterNetworkV6 } && address.ScopeId != 0 ? new IPAddress(address.GetAddressBytes()) : address;

    private static JsonDocument ParseData(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(data);
        }
        catch (JsonException error)
        {
            throw new ArgumentException("An entry's data isn't JSON.", nameof(data), error);
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new ArgumentException("An entry's data is a JSON object.", nameof(data));
        }

        return document;
    }
}
