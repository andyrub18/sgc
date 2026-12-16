namespace Sgc.Modules.Access.Contracts;

/// <summary>What a role is at one moment, as its audit facts carry it: in <c>RoleChanged</c>, before and after.</summary>
/// <param name="Name">The role's name.</param>
/// <param name="Description">Its description, which may be empty.</param>
/// <param name="Permissions">
/// The permissions it gives, in the ordinal order of their names. Tenant Admin's are the catalog's, but those every user holds, at that moment:
/// it holds them by definition, and none is stored (ADR-0028).
/// </param>
public sealed record RoleDetails(string Name, string Description, IReadOnlyList<string> Permissions)
{
    /// <summary>Whether <paramref name="other"/> has the same name, description and permissions, in the same order.</summary>
    public bool Equals(RoleDetails? other) =>
        other is not null && Name == other.Name && Description == other.Description && Permissions.SequenceEqual(other.Permissions, StringComparer.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(Description, StringComparer.Ordinal);
        foreach (var permission in Permissions)
        {
            hash.Add(permission, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}
