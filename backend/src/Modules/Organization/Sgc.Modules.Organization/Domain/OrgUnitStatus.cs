namespace Sgc.Modules.Organization.Domain;

/// <summary>Whether an org unit is part of the active org chart. Stored by name.</summary>
internal enum OrgUnitStatus
{
    /// <summary>In the org chart: it holds positions and sub-units, and its code is taken.</summary>
    Active,

    /// <summary>
    /// Kept, for what points to it (later phases), but out of the active org chart: nothing changes it any more, and its code is free again.
    /// Nothing is deleted.
    /// </summary>
    Archived,
}
