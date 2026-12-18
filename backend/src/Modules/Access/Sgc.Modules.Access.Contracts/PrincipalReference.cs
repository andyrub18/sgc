namespace Sgc.Modules.Access.Contracts;

/// <summary>
/// What a role assignment gives its role to, as an event or a response names it: its type and id, and its name at the time,
/// so that the audit log reads without looking anything up.
/// </summary>
/// <param name="Type">A user or a position.</param>
/// <param name="Id">The user's id (<c>UserId</c>) or the position's (<c>PositionId</c>), as <paramref name="Type"/> says.</param>
/// <param name="Name">The user's name, or the position's title.</param>
/// <param name="Code">The position's code, which tells apart positions of the same title; <see langword="null"/> for a user.</param>
public sealed record PrincipalReference(PrincipalType Type, Guid Id, string Name, string? Code);
