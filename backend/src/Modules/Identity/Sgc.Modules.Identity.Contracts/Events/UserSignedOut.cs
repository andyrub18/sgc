using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// A user signed out with <c>POST /bff/logout</c>, in the tenant the event is published for (ADR-0005). A session that simply expires raises nothing.
/// A security event, which the audit log records (ADR-0014): <c>identity.user.signed_out</c>, by the user, about the user.
/// </summary>
/// <param name="UserId">The user who signed out.</param>
/// <param name="OccurredAt">When the session ended.</param>
public sealed record UserSignedOut(UserId UserId, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "identity.user.signed_out";

    AuditSubject? IAuditFact.Subject => new("user", UserId.ToString());

    object? IAuditFact.Data => null;

    UserId? IAuditFact.Actor => UserId;
}
