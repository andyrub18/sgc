using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// A user signed in, in the tenant the event is published for (ADR-0005). A security event, which the audit log records (ADR-0014):
/// <c>identity.user.signed_in</c>, by the user, about the user, with <c>firstSignIn</c>.
/// </summary>
/// <param name="UserId">The user who signed in.</param>
/// <param name="OccurredAt">When the sign-in completed.</param>
/// <param name="FirstSignIn">
/// Whether it was the user's first sign-in in the tenant, whether it created their account in SGC or found it, created before
/// (a development account, Phase 1 task D1).
/// </param>
public sealed record UserSignedIn(UserId UserId, DateTimeOffset OccurredAt, bool FirstSignIn) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "identity.user.signed_in";

    AuditSubject? IAuditFact.Subject => new("user", UserId.ToString());

    object? IAuditFact.Data => new { FirstSignIn };

    UserId? IAuditFact.Actor => UserId;
}
