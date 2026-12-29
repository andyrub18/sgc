using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Modules.Access.Infrastructure;

/// <summary>A role and its version.</summary>
internal sealed record VersionedRole(Role Role, uint Xmin)
{
    /// <summary>The version, as the API gives it.</summary>
    public string Version => RoleVersions.Text(Xmin);
}

/// <summary>
/// A role's version (task E9): Postgres's <c>xmin</c>, which each change of the row replaces, as text that clients treat as opaque. The API gives it with the role,
/// and a change gives it back, so that nobody undoes a change they haven't seen.
/// </summary>
internal static class RoleVersions
{
    /// <summary>The roles with their versions. Call it last: a query can't sort or filter what it returns.</summary>
    public static IQueryable<VersionedRole> WithVersions(this IQueryable<Role> roles) =>
        roles.Select(role => new VersionedRole(role, EF.Property<uint>(role, ConcurrencyTokenExtensions.XminColumn)));

    /// <summary>The version of a role that <paramref name="db"/> tracks: as it was read, or as saving it left it.</summary>
    public static string VersionOf(this AccessDbContext db, Role role) =>
        Text(db.Entry(role).Property<uint>(ConcurrencyTokenExtensions.XminColumn).CurrentValue);

    public static string Text(uint xmin) => xmin.ToString(CultureInfo.InvariantCulture);
}
