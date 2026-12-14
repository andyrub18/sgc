namespace Sgc.Modules.Organization.Contracts;

/// <summary>
/// A position as an event names it: its id, and its code and title at the time, so that the audit log reads without looking anything up.
/// </summary>
/// <param name="Id">The position.</param>
/// <param name="Code">Its code at the time.</param>
/// <param name="Title">Its title at the time.</param>
public sealed record PositionReference(PositionId Id, string Code, string Title);
