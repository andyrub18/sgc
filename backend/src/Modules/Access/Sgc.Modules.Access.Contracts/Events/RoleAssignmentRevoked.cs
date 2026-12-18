using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Events;

/// <summary>
/// A role assignment was revoked: it ends now, or, if it hadn't started, at its start, so it never gave the role. The row stays, for the history.
/// A security action, which the audit log records with the end before and after (ADR-0014): <c>access.role_assignment.revoked</c>,
/// by <see cref="RevokedBy"/>, about the assignment under the role's and the principal's names.
/// </summary>
/// <param name="RoleAssignmentId">The role assignment.</param>
/// <param name="Assignment">The role, the principal, the scope and the start, with names at the time.</param>
/// <param name="ValidToBefore">Its end before, excluded, in UTC, which hadn't come yet; <see langword="null"/> when it had none.</param>
/// <param name="ValidTo">Its end now, excluded, in UTC: when it was revoked, or its start if it hadn't started.</param>
/// <param name="RevokedBy">The user who revoked it.</param>
/// <param name="OccurredAt">When they revoked it.</param>
public sealed record RoleAssignmentRevoked(
    RoleAssignmentId RoleAssignmentId,
    RoleAssignmentDetails Assignment,
    DateTimeOffset? ValidToBefore,
    DateTimeOffset ValidTo,
    UserId RevokedBy,
    DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "access.role_assignment.revoked";

    AuditSubject? IAuditFact.Subject =>
        new("role_assignment", RoleAssignmentId.ToString(), $"{Assignment.Role.Name} · {Assignment.Principal.Name}");

    object? IAuditFact.Data => new
    {
        Assignment.Role,
        Assignment.Principal,
        Assignment.Unit,
        Assignment.IncludeSubUnits,
        Assignment.ValidFrom,
        Before = new { ValidTo = ValidToBefore },
        After = new { ValidTo },
    };

    UserId? IAuditFact.Actor => RevokedBy;
}
