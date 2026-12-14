namespace Sgc.Modules.Organization.Contracts.Queries;

/// <summary>An org unit as <see cref="IOrganizationQueries.FindUnitsAsync"/> gives it: a role assignment's scope (ADR-0007), or a unit to show.</summary>
/// <param name="Id">The unit.</param>
/// <param name="Code">Its code.</param>
/// <param name="Name">Its name.</param>
/// <param name="Path">Its path, as <see cref="IOrganizationQueries"/> describes it.</param>
/// <param name="IsArchived">Whether it's archived: it keeps its place in the tree, and takes no new sub-unit or position.</param>
public sealed record OrgUnitSummary(OrgUnitId Id, string Code, string Name, string Path, bool IsArchived);
