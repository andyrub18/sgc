namespace Sgc.Modules.Organization.Contracts;

/// <summary>What a change of a position can change, at one moment: in <c>PositionChanged</c>, before and after.</summary>
/// <param name="Unit">The unit the position is in.</param>
/// <param name="Code">The position's code.</param>
/// <param name="Title">The position's title.</param>
/// <param name="ReportsTo">The position it reports to, or <see langword="null"/> for none.</param>
public sealed record PositionDetails(OrgUnitReference Unit, string Code, string Title, PositionReference? ReportsTo);
