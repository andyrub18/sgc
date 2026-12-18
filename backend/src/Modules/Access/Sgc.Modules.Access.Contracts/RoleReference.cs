namespace Sgc.Modules.Access.Contracts;

/// <summary>A role as an event or a role assignment names it: its id, and its name at the time, so that the audit log reads without looking anything up.</summary>
/// <param name="Id">The role.</param>
/// <param name="Name">Its name at the time.</param>
public sealed record RoleReference(RoleId Id, string Name);
