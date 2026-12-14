using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Features.Assignments;

/// <summary>An assignment as a write returns it.</summary>
/// <param name="Id">The assignment.</param>
/// <param name="PositionId">The position the user holds.</param>
/// <param name="UserId">The user.</param>
/// <param name="Kind">Primary or acting.</param>
/// <param name="StartsAt">When the user starts holding the position, in UTC.</param>
/// <param name="EndsAt">
/// When they stop, excluded, in UTC, or <see langword="null"/> when the assignment has no end. Equal to <paramref name="StartsAt"/> when it was
/// withdrawn before it started.
/// </param>
internal sealed record AssignmentResponse(
    AssignmentId Id, PositionId PositionId, UserId UserId, AssignmentKind Kind, DateTimeOffset StartsAt, DateTimeOffset? EndsAt)
{
    public static AssignmentResponse From(Assignment assignment) =>
        new(assignment.Id, assignment.PositionId, assignment.UserId, assignment.Kind, assignment.StartsAt, assignment.EndsAt);
}
