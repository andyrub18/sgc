using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// An administrator sent an invited user's invitation again (Phase 1 task D3, ADR-0027): Identity's handler asks the identity provider for a new link,
/// and the earlier ones stay valid until they expire. A security action, which the audit log records (ADR-0014): <c>identity.user.invitation_resent</c>,
/// by the administrator, about the user.
/// </summary>
/// <param name="UserId">The invited user.</param>
/// <param name="DisplayName">Their name.</param>
/// <param name="ResentBy">The administrator who sent it again.</param>
/// <param name="OccurredAt">When it was asked.</param>
public sealed record UserInvitationResent(UserId UserId, string DisplayName, UserId ResentBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "identity.user.invitation_resent";

    AuditSubject? IAuditFact.Subject => new("user", UserId.ToString(), DisplayName);

    object? IAuditFact.Data => null;

    UserId? IAuditFact.Actor => ResentBy;
}
