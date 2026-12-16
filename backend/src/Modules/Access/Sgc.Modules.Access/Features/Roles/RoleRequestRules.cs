using Sgc.Modules.Access.Domain;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Access.Features.Roles;

/// <summary>The rules that a new role and a change of one share: its name, its description and its permissions (task C2).</summary>
internal static class RoleRequestRules
{
    /// <summary>
    /// The most permissions a request may list: more than the catalog will ever hold, so that a request can't make the validator report
    /// thousands of errors.
    /// </summary>
    public const int MaxPermissions = 500;

    /// <summary>
    /// The name: 1 to 100 characters on one line, once trimmed. The description: up to 500 characters on one line, once trimmed, and not null.
    /// The permissions: a list, which may be empty, of at most 500. Each permission: in the catalog (<c>access.role.permission_unknown</c>), and not one every user holds (<c>access.role.permission_every_user</c>),
    /// reported on its place in the list, such as <c>permissions[2]</c>.
    /// </summary>
    public static void ValidateRole(
        this ValidationErrors errors, string? name, string? description, IReadOnlyList<string?>? permissions, PermissionCatalog catalog)
    {
        var trimmedName = name?.Trim();
        errors.Required("Name", trimmedName).Length("Name", trimmedName, 1, Role.NameMaxLength);
        if (trimmedName is not null && Role.HasControlCharacter(trimmedName))
        {
            errors.Add("Name", ValidationCodes.Format);
        }

        // It may be empty, but not null: a body that sends null has it, and WithRequestValidation lets it through.
        var trimmedDescription = description?.Trim();
        if (trimmedDescription is null)
        {
            errors.Add("Description", ValidationCodes.Required);
        }

        errors.Length("Description", trimmedDescription, 0, Role.DescriptionMaxLength);
        if (trimmedDescription is not null && Role.HasControlCharacter(trimmedDescription))
        {
            errors.Add("Description", ValidationCodes.Format);
        }

        // It may be empty, but not null.
        if (permissions is null)
        {
            errors.Add("Permissions", ValidationCodes.Required);
            return;
        }

        if (permissions.Count > MaxPermissions)
        {
            errors.Add("Permissions", ValidationCodes.Length);
            return;
        }

        for (var i = 0; i < permissions.Count; i++)
        {
            var permission = permissions[i] is { } candidate ? catalog.Find(candidate) : null;
            if (permission is null)
            {
                errors.Add($"Permissions[{i}]", AccessErrors.PermissionUnknown);
            }
            else if (permission.Reach == PermissionReach.EveryUser)
            {
                errors.Add($"Permissions[{i}]", AccessErrors.PermissionEveryUser);
            }
        }
    }
}
