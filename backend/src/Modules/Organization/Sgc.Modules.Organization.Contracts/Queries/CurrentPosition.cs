namespace Sgc.Modules.Organization.Contracts.Queries;

/// <summary>A position a user holds now, as <see cref="IOrganizationQueries.FindCurrentPositionsAsync"/> gives it, to show beside the user.</summary>
/// <param name="AssignmentId">The assignment that gives it.</param>
/// <param name="Position">The position, with its code and title.</param>
/// <param name="Unit">The position's unit, with its code and name.</param>
/// <param name="Kind">Primary or acting.</param>
public sealed record CurrentPosition(AssignmentId AssignmentId, PositionReference Position, OrgUnitReference Unit, AssignmentKind Kind);
