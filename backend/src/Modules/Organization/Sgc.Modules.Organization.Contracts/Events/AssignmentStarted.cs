using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// A user was given a position, from a start to an optional end, which may both be in the past or the future. A security action, which the audit
/// log records (ADR-0014): the holder gets the roles assigned to the position (ADR-0007). <c>organization.assignment.started</c>,
/// by <see cref="StartedBy"/>, about the assignment under the user's name and the position's title.
/// </summary>
/// <param name="AssignmentId">The assignment.</param>
/// <param name="Position">The position, with its code and title at the time.</param>
/// <param name="Unit">The position's unit at the time.</param>
/// <param name="UserId">The user who holds it.</param>
/// <param name="UserName">The user's name at the time.</param>
/// <param name="Kind">Primary or acting.</param>
/// <param name="StartsAt">When the user starts holding the position, in UTC.</param>
/// <param name="EndsAt">When they stop, excluded, in UTC; <see langword="null"/> when the assignment has no end.</param>
/// <param name="StartedBy">The user who gave the position.</param>
/// <param name="OccurredAt">When they gave it.</param>
public sealed record AssignmentStarted(
    AssignmentId AssignmentId,
    PositionReference Position,
    OrgUnitReference Unit,
    UserId UserId,
    string UserName,
    AssignmentKind Kind,
    DateTimeOffset StartsAt,
    DateTimeOffset? EndsAt,
    UserId StartedBy,
    DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.assignment.started";

    AuditSubject? IAuditFact.Subject => new("assignment", AssignmentId.ToString(), $"{UserName} · {Position.Title}");

    object? IAuditFact.Data => new { Position, Unit, User = new { Id = UserId, Name = UserName }, Kind, StartsAt, EndsAt };

    UserId? IAuditFact.Actor => StartedBy;
}
