using System.Collections.Frozen;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// The permissions that exist (ADR-0007): the names each module registers from its Contracts with
/// <see cref="PermissionAuthorization.AddPermissions"/>. Tenants can't add to it.
/// </summary>
/// <remarks>
/// <para>Task D5 keeps it minimal: the names alone. The localized labels come with the Access module (Phase 1).</para>
/// <para>The Host's build refuses an endpoint whose <see cref="PermissionAuthorization.RequirePermission{TBuilder}"/> names a permission
/// outside the catalog, and <c>GET /bff/user</c> lists the user's permissions from it.</para>
/// </remarks>
public sealed class PermissionCatalog
{
    private readonly FrozenSet<string> _names;

    internal PermissionCatalog(IEnumerable<string> names)
    {
        _names = names.ToFrozenSet(StringComparer.Ordinal);
        Names = [.. _names.Order(StringComparer.Ordinal)];
    }

    /// <summary>A catalog without permissions: an app whose modules register none.</summary>
    internal static PermissionCatalog Empty { get; } = new([]);

    /// <summary>Every permission's name, in ordinal order.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Whether <paramref name="permission"/> is in the catalog. Names are compared exactly, case included.</summary>
    public bool Contains(string permission) => _names.Contains(permission);
}

/// <summary>One permission that a module registered, which <see cref="PermissionCatalog"/> collects.</summary>
internal sealed record PermissionRegistration(string Name);
