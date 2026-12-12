namespace Sgc.Modules.Organization.Contracts;

/// <summary>What a change of an org unit can change, at one moment: in <c>OrgUnitChanged</c>, before and after.</summary>
/// <param name="Code">The unit's code.</param>
/// <param name="Name">The unit's name.</param>
/// <param name="Type">The unit's type.</param>
public sealed record OrgUnitDetails(string Code, string Name, string Type);
