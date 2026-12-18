namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Where a user holds a permission now (ADR-0007; Phase 1 task C6): the whole tenant, some org units, or nowhere.
/// <see cref="IPermissionResolver.FindScopeAsync"/> gives it. A handler's resource check asks whether it covers a unit (<see cref="Covers"/>),
/// and a query computes the same in SQL, on the paths it lists: <c>path &lt;@ ANY(@subtrees) OR path = ANY(@units)</c>.
/// </summary>
/// <remarks>
/// It's the union of the scopes of the role assignments that give the permission now. Paths are written as <c>ltree</c> writes them
/// (<see cref="OrgUnitResource.Path"/>), and compared exactly.
/// </remarks>
public sealed class PermissionScope
{
    private readonly string[] _subtrees;
    private readonly string[] _units;

    private PermissionScope(bool isTenantWide, string[] subtrees, string[] units) => (IsTenantWide, _subtrees, _units) = (isTenantWide, subtrees, units);

    /// <summary>Nowhere: the user doesn't hold the permission.</summary>
    public static PermissionScope None { get; } = new(isTenantWide: false, [], []);

    /// <summary>The whole tenant, every unit and the top level: a Tenant-scope assignment gives it, and every active user holds an EveryUser permission so.</summary>
    public static PermissionScope Tenant { get; } = new(isTenantWide: true, [], []);

    /// <summary>Whether it's the whole tenant.</summary>
    public bool IsTenantWide { get; }

    /// <summary>Whether it covers nothing at all.</summary>
    public bool IsNone => !IsTenantWide && _subtrees.Length == 0 && _units.Length == 0;

    /// <summary>The paths of the units it covers with their sub-units, in ordinal order: <c>path &lt;@ ANY(@subtrees)</c>. Empty when it's the whole tenant.</summary>
    public IReadOnlyList<string> Subtrees => _subtrees;

    /// <summary>The paths of the units it covers without their sub-units, in ordinal order: <c>path = ANY(@units)</c>. Empty when it's the whole tenant.</summary>
    public IReadOnlyList<string> Units => _units;

    /// <summary>
    /// The scope of role assignments on units: each unit of <paramref name="subtrees"/> with its sub-units, and each of <paramref name="units"/> alone.
    /// <see cref="None"/> when both are empty.
    /// </summary>
    /// <param name="subtrees">The paths of the units covered with their sub-units.</param>
    /// <param name="units">The paths of the units covered alone.</param>
    public static PermissionScope OnUnits(IEnumerable<string> subtrees, IEnumerable<string> units)
    {
        ArgumentNullException.ThrowIfNull(subtrees);
        ArgumentNullException.ThrowIfNull(units);

        string[] withSubUnits = [.. subtrees.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string[] alone = [.. units.Distinct(StringComparer.Ordinal).Where(path => !withSubUnits.Any(top => IsWithin(path, top))).Order(StringComparer.Ordinal)];
        return withSubUnits.Length == 0 && alone.Length == 0 ? None : new PermissionScope(isTenantWide: false, withSubUnits, alone);
    }

    /// <summary>
    /// Whether it covers <paramref name="resource"/> (ADR-0007): the tenant covers everything; a unit of <see cref="Units"/> itself;
    /// a unit of <see cref="Subtrees"/> itself and every unit under it. Only the tenant covers the top level.
    /// </summary>
    public bool Covers(OrgUnitResource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        return IsTenantWide
            || (resource.Path is { } path
                && (_units.Contains(path, StringComparer.Ordinal) || _subtrees.Any(top => IsWithin(path, top))));
    }

    // ltree's <@: the path itself, or one that starts with it followed by a dot, label by label. "x.abc" isn't within "x.ab".
    private static bool IsWithin(string path, string top) =>
        string.Equals(path, top, StringComparison.Ordinal)
        || (path.Length > top.Length && path[top.Length] == '.' && path.StartsWith(top, StringComparison.Ordinal));
}
