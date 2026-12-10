using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Contracts;

/// <summary>
/// An integration event that the audit log records (ADR-0014, ADR-0022). The module that publishes it describes the fact,
/// and the Audit module appends it to the tenant's hash chain.
/// </summary>
/// <remarks>
/// <para>
/// Implement every member explicitly except <see cref="FactId"/> and <see cref="OccurredAt"/>, so that the description stays out of the event's JSON.
/// The Audit module's <c>AuditFactHandler</c> needs one <c>HandleAsync</c> for the event, which an architecture test checks.
/// </para>
/// <para>
/// What a fact says is hashed into the chain for good: its action keeps its meaning once shipped, and its data evolves by addition, like the event.
/// A fact the audit log can't append goes to the dead letters: an action, subject type or subject id longer than its column, data that isn't an object,
/// or a member that throws.
/// </para>
/// </remarks>
public interface IAuditFact : IIntegrationEvent
{
    /// <summary>
    /// The fact's own id, a UUIDv7 created with the event: <c>public Guid FactId { get; init; } = Guid.CreateVersion7();</c>.
    /// It becomes the entry's id, so a fact delivered twice is appended once. Being public, it's stored in the event's JSON.
    /// Never copy an audited event with <c>with</c>: the copy keeps the id, so the log keeps only the first of the two. Create each event with its constructor.
    /// </summary>
    Guid FactId { get; }

    /// <summary>
    /// What happened, as <c>&lt;module&gt;.&lt;resource&gt;.&lt;verb&gt;</c> in the past tense, such as <c>tenancy.branding.changed</c>:
    /// lowercase, at most 100 characters.
    /// </summary>
    string Action { get; }

    /// <summary>What it happened to, if anything.</summary>
    AuditSubject? Subject { get; }

    /// <summary>
    /// The details, written as a JSON object (<c>{}</c> when <see langword="null"/>): camelCase names, ids as UUID strings, enums as their camelCase names.
    /// <c>long</c>, <c>ulong</c>, <c>decimal</c>, <c>Int128</c>, <c>UInt128</c> and <c>BigInteger</c> values are written as strings,
    /// since the chain's canonical form refuses a number with more digits than a double keeps (ADR-0023).
    /// </summary>
    object? Data { get; }

    /// <summary>The user who did it, or <see langword="null"/> for the system itself.</summary>
    UserId? Actor { get; }

    /// <summary>The user the actor acted for, through a delegation.</summary>
    UserId? OnBehalfOf => null;

    /// <summary>When it happened.</summary>
    DateTimeOffset OccurredAt { get; }

    /// <summary>
    /// The tenant the fact is about, when it names one. A fact handled in another tenant can't be appended to the right chain,
    /// so it goes to the dead letters (ADR-0022).
    /// </summary>
    TenantId? ConcernedTenant => null;
}
