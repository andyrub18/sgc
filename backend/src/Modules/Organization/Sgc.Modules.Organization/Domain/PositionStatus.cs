namespace Sgc.Modules.Organization.Domain;

/// <summary>Whether a position is part of the active org chart. Stored by name.</summary>
internal enum PositionStatus
{
    /// <summary>In the org chart: it may be held, report to a position, be its unit's head, and its code is taken.</summary>
    Active,

    /// <summary>
    /// Kept, for what points to it (assignments, later phases), but out of the active org chart: nothing changes it any more, and its code is free again.
    /// Nothing is deleted.
    /// </summary>
    Archived,
}
