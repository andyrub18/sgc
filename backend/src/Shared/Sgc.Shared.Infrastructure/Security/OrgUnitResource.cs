namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Where a resource sits in the tenant's org chart, for a handler's resource check (ADR-0007; Phase 1 task C6): an org unit, by its path,
/// or the tenant's top level, above every unit, where a top-level unit is created, or moved to and from.
/// </summary>
/// <remarks>
/// A handler passes it to <see cref="ResourceAuthorization.AuthorizeOnUnitAsync"/>. A scope covers it as ADR-0007 says (<see cref="PermissionScope.Covers"/>):
/// the tenant covers everything, the top level included; a unit covers itself, and its sub-units when its role assignment includes them.
/// </remarks>
public sealed record OrgUnitResource
{
    // How the top level is written in a log, where a unit's path stands.
    internal const string TopLevelText = "(top level)";

    private OrgUnitResource(string? path) => Path = path;

    /// <summary>The tenant's top level, above every unit: only Tenant scope covers it.</summary>
    public static OrgUnitResource TopLevel { get; } = new(path: null);

    /// <summary>
    /// The unit's path as <c>ltree</c> writes it, its ancestors' labels then its own, separated by dots (<c>IOrganizationQueries</c>),
    /// or <see langword="null"/> for the top level.
    /// </summary>
    public string? Path { get; }

    /// <summary>The org unit at <paramref name="path"/>.</summary>
    /// <param name="path">The unit's path, as <c>ltree</c> writes it.</param>
    /// <exception cref="ArgumentException">The path is empty.</exception>
    public static OrgUnitResource At(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new OrgUnitResource(path);
    }

    public override string ToString() => Path ?? TopLevelText;
}
