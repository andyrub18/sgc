using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Events;

/// <summary>
/// A role assignment's end changed: later, earlier, or removed. A security action, which the audit log records with the end before and after
/// (ADR-0014): <c>access.role_assignment.changed</c>, by <see cref="ChangedBy"/>, about the assignment under the role's and the principal's names.
/// Revoking it is <see cref="RoleAssignmentRevoked"/>.
/// </summary>
/// <param name="RoleAssignmentId">The role assignment.</param>
/// <param name="Assignment">The role, the principal, the scope and the start, with names at the time.</param>
/// <param name="ValidToBefore">Its end before the change, excluded, in UTC; <see langword="null"/> when it had none.</param>
/// <param name="ValidTo">Its end after the change, excluded, in UTC; <see langword="null"/> when it has none. It differs from <paramref name="ValidToBefore"/>.</param>
/// <param name="ChangedBy">The user who changed it.</param>
/// <param name="OccurredAt">When it changed.</param>
public sealed record RoleAssignmentChanged(
    RoleAssignmentId RoleAssignmentId,
    RoleAssignmentDetails Assignment,
    DateTimeOffset? ValidToBefore,
    DateTimeOffset? ValidTo,
    UserId ChangedBy,
    DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "access.role_assignment.changed";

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

    UserId? IAuditFact.Actor => ChangedBy;
}
