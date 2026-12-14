namespace Sgc.Modules.Organization.Contracts.Queries;

/// <summary>A position as <see cref="IOrganizationQueries.FindPositionsAsync"/> gives it: a role assignment's principal (ADR-0007), or a position to show.</summary>
/// <param name="Id">The position.</param>
/// <param name="Code">Its code.</param>
/// <param name="Title">Its title.</param>
/// <param name="Unit">Its unit, with the unit's code and name.</param>
/// <param name="IsArchived">Whether it's archived: it has no holder, now or later, and takes no new one.</param>
public sealed record PositionSummary(PositionId Id, string Code, string Title, OrgUnitReference Unit, bool IsArchived);
