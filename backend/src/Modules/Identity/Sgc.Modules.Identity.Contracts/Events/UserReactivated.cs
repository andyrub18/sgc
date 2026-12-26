using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// An administrator reactivated a user (Phase 1 task D5): Identity's handler enables their account at the identity provider, so they sign in again,
/// or an invited user's links that haven't expired work again (ADR-0027). A security action, which the audit log records (ADR-0014):
/// <c>identity.user.reactivated</c>, by the administrator, about the user, with <c>status</c>.
/// </summary>
/// <param name="UserId">The user.</param>
/// <param name="DisplayName">Their name.</param>
/// <param name="Status">The status they got back: Active, or Invited when they never signed in.</param>
/// <param name="ReactivatedBy">The administrator.</param>
/// <param name="OccurredAt">When they were reactivated.</param>
public sealed record UserReactivated(UserId UserId, string DisplayName, UserStatus Status, UserId ReactivatedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "identity.user.reactivated";

    AuditSubject? IAuditFact.Subject => new("user", UserId.ToString(), DisplayName);

    object? IAuditFact.Data => new { Status };

    UserId? IAuditFact.Actor => ReactivatedBy;
}
