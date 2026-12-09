using System.Net;
using Sgc.Modules.Identity.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Domain;

/// <summary>
/// One fact of a tenant's audit log (ADR-0014): who did what, to what, when, and from where. Entries are appended in order and never change:
/// each one's <see cref="Hash"/> covers its content and the <see cref="PrevHash"/> of the entry before it, so editing or removing an entry breaks the chain.
/// </summary>
/// <remarks>
/// The database enforces it too (<c>audit.entries</c>, task F1): the application role may only insert and read, and a trigger refuses
/// any update, delete or truncate. Entries are appended by the module itself, from the integration events other modules publish (task F2).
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

    // For EF Core. The factory comes with the appender (task F2).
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
}
