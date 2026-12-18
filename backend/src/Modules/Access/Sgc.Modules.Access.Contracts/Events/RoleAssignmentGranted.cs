using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Contracts.Events;

/// <summary>
/// A role was given to a user or a position, within a scope, from a start to an optional end. A security action, which the audit log records
/// (ADR-0014): <c>access.role_assignment.granted</c>, by <see cref="GrantedBy"/>, about the assignment under the role's and the principal's names.
/// </summary>
/// <param name="RoleAssignmentId">The new role assignment.</param>
/// <param name="Assignment">The role, the principal, the scope and the start, with names at the time.</param>
/// <param name="ValidTo">When it stops giving the role, excluded, in UTC; <see langword="null"/> when it has no end.</param>
/// <param name="GrantedBy">The user who gave it, or <see langword="null"/> when SGC itself did, as the development tenant's seeder will (task C7).</param>
/// <param name="OccurredAt">When it was given.</param>
public sealed record RoleAssignmentGranted(
    RoleAssignmentId RoleAssignmentId, RoleAssignmentDetails Assignment, DateTimeOffset? ValidTo, UserId? GrantedBy, DateTimeOffset OccurredAt)
    : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "access.role_assignment.granted";

    AuditSubject? IAuditFact.Subject =>
        new("role_assignment", RoleAssignmentId.ToString(), $"{Assignment.Role.Name} · {Assignment.Principal.Name}");

    object? IAuditFact.Data => new
    {
        Assignment.Role,
        Assignment.Principal,
        Assignment.Unit,
        Assignment.IncludeSubUnits,
        Assignment.ValidFrom,
        ValidTo,
    };

    UserId? IAuditFact.Actor => GrantedBy;
}
