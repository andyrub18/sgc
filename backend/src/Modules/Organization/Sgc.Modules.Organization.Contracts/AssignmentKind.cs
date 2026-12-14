namespace Sgc.Modules.Organization.Contracts;

/// <summary>How a user holds a position (docs/vision.md). Stored by name, and written in JSON as its camelCase name.</summary>
public enum AssignmentKind
{
    /// <summary>The user's own position. A user has at most one primary assignment at a time.</summary>
    Primary,

    /// <summary>An interim, beside the user's primary assignment. A user may hold any number of acting assignments at once.</summary>
    Acting,
}
