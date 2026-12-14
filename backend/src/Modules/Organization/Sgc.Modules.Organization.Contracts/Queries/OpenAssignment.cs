namespace Sgc.Modules.Organization.Contracts.Queries;

/// <summary>
/// A user's assignment that hasn't ended, as <see cref="IOrganizationQueries.FindOpenAssignmentsAsync"/> gives it: what Access needs to know which
/// positions the user holds at a given instant (ADR-0007). It names things by id only, so the authz version covers every value in it.
/// </summary>
/// <param name="Id">The assignment.</param>
/// <param name="PositionId">The position the user holds, a principal of role assignments.</param>
/// <param name="UnitId">The position's unit.</param>
/// <param name="UnitPath">The unit's path, as <see cref="IOrganizationQueries"/> describes it.</param>
/// <param name="Kind">Primary or acting: both give the position's roles.</param>
/// <param name="StartsAt">When the user starts holding the position, in UTC: in the past for a current assignment, in the future for a later one.</param>
/// <param name="EndsAt">When they stop, excluded, in UTC, after now; <see langword="null"/> when the assignment has no end.</param>
public sealed record OpenAssignment(
    AssignmentId Id, PositionId PositionId, OrgUnitId UnitId, string UnitPath, AssignmentKind Kind, DateTimeOffset StartsAt, DateTimeOffset? EndsAt);
