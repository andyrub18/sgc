using System.Collections.Frozen;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// The permissions that exist (ADR-0007): the names each module registers from its Contracts with
/// <see cref="PermissionAuthorization.AddPermissions"/>, each with its module and its reach (ADR-0028). Tenants can't add to it.
/// </summary>
/// <remarks>
/// <para>A permission's label and description aren't here: they're web messages, keyed by the permission's name (Phase 1 spec, §1).</para>
/// <para>The Host's build refuses an endpoint whose <see cref="PermissionAuthorization.RequirePermission{TBuilder}"/> names a permission
/// outside the catalog, and <c>GET /bff/user</c> lists the user's permissions from it.</para>
/// </remarks>
public sealed class PermissionCatalog
{
    private readonly FrozenDictionary<string, PermissionDefinition> _permissions;

    internal PermissionCatalog(IEnumerable<PermissionRegistration> registrations)
    {
        _permissions = registrations
            .Select(registration => new PermissionDefinition(registration.Name, ModuleOf(registration.Name), registration.Reach))
            .ToFrozenDictionary(permission => permission.Name, StringComparer.Ordinal);
        Permissions = [.. _permissions.Values.OrderBy(permission => permission.Name, StringComparer.Ordinal)];
        Names = [.. Permissions.Select(permission => permission.Name)];
    }

    /// <summary>A catalog without permissions: an app whose modules register none.</summary>
    internal static PermissionCatalog Empty { get; } = new([]);

    /// <summary>Every permission, with its module and its reach, in the ordinal order of the names.</summary>
    public IReadOnlyList<PermissionDefinition> Permissions { get; }

    /// <summary>Every permission's name, in ordinal order.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Whether <paramref name="permission"/> is in the catalog. Names are compared exactly, case included.</summary>
    public bool Contains(string permission) => _permissions.ContainsKey(permission);

    /// <summary>The permission named <paramref name="permission"/>, or <c>null</c> if it isn't in the catalog. Names are compared exactly, case included.</summary>
    public PermissionDefinition? Find(string permission) => _permissions.GetValueOrDefault(permission);

    // A name has two segments or more (AddPermissions checks it), and the first names the module that owns it: audit.read is the Audit module's.
    private static string ModuleOf(string name) => name[..name.IndexOf('.', StringComparison.Ordinal)];
}

/// <summary>A permission in the <see cref="PermissionCatalog"/>.</summary>
/// <param name="Name">The permission's name, such as <c>tenancy.branding.manage</c>.</param>
/// <param name="Module">The module that owns it: the name's first segment, such as <c>tenancy</c>.</param>
/// <param name="Reach">What its resources belong to, and so how a user holds it (ADR-0028).</param>
public sealed record PermissionDefinition(string Name, string Module, PermissionReach Reach);

/// <summary>One permission that a module registered, with its reach, which <see cref="PermissionCatalog"/> collects.</summary>
internal sealed record PermissionRegistration(string Name, PermissionReach Reach);
