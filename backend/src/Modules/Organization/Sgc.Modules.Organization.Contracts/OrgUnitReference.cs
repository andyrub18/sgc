namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// An org unit as an event names it: its id, and its code and name at the time, so that the audit log reads without looking anything up.
/// </summary>
/// <param name="Id">The unit.</param>
/// <param name="Code">Its code at the time.</param>
/// <param name="Name">Its name at the time.</param>
public sealed record OrgUnitReference(OrgUnitId Id, string Code, string Name);
