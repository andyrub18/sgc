using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Contracts.Events;

/// <summary>
/// An administrator deactivated a user (Phase 1 task D5): their next request ends their session, and Identity's handler disables their account at the
/// identity provider and ends its sessions. Deactivating an invited user withdraws the invitation (ADR-0027). Their assignments and role assignments stay.
/// A security action, which the audit log records (ADR-0014): <c>identity.user.deactivated</c>, by the administrator, about the user,
/// with <c>previousStatus</c>.
/// </summary>
/// <param name="UserId">The user.</param>
/// <param name="DisplayName">Their name.</param>
/// <param name="PreviousStatus">Active, or Invited when it withdrew an invitation.</param>
/// <param name="DeactivatedBy">The administrator.</param>
/// <param name="OccurredAt">When they were deactivated.</param>
public sealed record UserDeactivated(UserId UserId, string DisplayName, UserStatus PreviousStatus, UserId DeactivatedBy, DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "identity.user.deactivated";

    AuditSubject? IAuditFact.Subject => new("user", UserId.ToString(), DisplayName);

    object? IAuditFact.Data => new { PreviousStatus };

    UserId? IAuditFact.Actor => DeactivatedBy;
}
