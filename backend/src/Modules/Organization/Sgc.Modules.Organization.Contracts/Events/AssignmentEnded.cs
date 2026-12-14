using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Contracts.Events;

/// <summary>
/// An assignment's end was set or brought closer: by hand, or because a new primary assignment of the user replaced it.
/// A security action, which the audit log records with the end before and after (ADR-0014): <c>organization.assignment.ended</c>,
/// by <see cref="EndedBy"/>, about the assignment under the user's name and the position's title.
/// An end equal to <see cref="StartsAt"/> withdraws an assignment that hadn't started: it never gave the position.
/// </summary>
/// <param name="AssignmentId">The assignment.</param>
/// <param name="Position">The position, with its code and title at the time.</param>
/// <param name="Unit">The position's unit at the time.</param>
/// <param name="UserId">The user who held it.</param>
/// <param name="UserName">The user's name at the time.</param>
/// <param name="Kind">Primary or acting.</param>
/// <param name="StartsAt">When the assignment starts, in UTC.</param>
/// <param name="EndsAtBefore">Its end before, in UTC, or <see langword="null"/> when it had none. Always after <paramref name="EndsAt"/>.</param>
/// <param name="EndsAt">Its end now, excluded, in UTC. Never before <paramref name="StartsAt"/>.</param>
/// <param name="ReplacedBy">The primary assignment that replaced it, or <see langword="null"/> when it was ended by hand.</param>
/// <param name="EndedBy">The user whose request ended it.</param>
/// <param name="OccurredAt">When they ended it.</param>
public sealed record AssignmentEnded(
    AssignmentId AssignmentId,
    PositionReference Position,
    OrgUnitReference Unit,
    UserId UserId,
    string UserName,
    AssignmentKind Kind,
    DateTimeOffset StartsAt,
    DateTimeOffset? EndsAtBefore,
    DateTimeOffset EndsAt,
    AssignmentId? ReplacedBy,
    UserId EndedBy,
    DateTimeOffset OccurredAt) : IAuditFact
{
    /// <inheritdoc />
    public Guid FactId { get; init; } = Guid.CreateVersion7();

    string IAuditFact.Action => "organization.assignment.ended";

    AuditSubject? IAuditFact.Subject => new("assignment", AssignmentId.ToString(), $"{UserName} · {Position.Title}");

    object? IAuditFact.Data => new
    {
        Position,
        Unit,
        User = new { Id = UserId, Name = UserName },
        Kind,
        StartsAt,
        Before = new { EndsAt = EndsAtBefore },
        After = new { EndsAt },
        ReplacedBy,
    };

    UserId? IAuditFact.Actor => EndedBy;
}
