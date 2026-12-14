namespace Sgc.Modules.Organization.Domain;

/// <summary>Where an assignment stands at an instant (<see cref="Assignment.StateAt"/>). Computed, never stored (Phase 1 task B5).</summary>
internal enum AssignmentState
{
    /// <summary>It starts later: the user will hold the position.</summary>
    Future,

    /// <summary>It has started and hasn't ended: the user holds the position.</summary>
    Current,

    /// <summary>It has ended: the user held the position.</summary>
    Past,

    /// <summary>It was ended at its start, before it began: the user never held the position.</summary>
    Withdrawn,
}
