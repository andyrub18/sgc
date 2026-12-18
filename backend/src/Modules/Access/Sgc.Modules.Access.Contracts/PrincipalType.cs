namespace Sgc.Modules.Access.Contracts;

/// <summary>
/// What a role assignment gives its role to (ADR-0007). Stored by name, and written in JSON as its camelCase name.
/// Groups come in a later phase.
/// </summary>
public enum PrincipalType
{
    /// <summary>A user of the Identity module, directly.</summary>
    User,

    /// <summary>A position of the Organization module: each of its current holders, primary or acting, holds the role.</summary>
    Position,
}
