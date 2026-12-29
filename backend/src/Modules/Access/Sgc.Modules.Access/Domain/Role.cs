using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Domain;

/// <summary>
/// A named set of permissions that a tenant gives to users or positions, within a scope (docs/vision.md, ADR-0007). Phase 1 task C2.
/// </summary>
/// <remarks>
/// <para>
/// Tenant Admin is built in (ADR-0028): one per tenant, known by its template key <see cref="TenantAdminKey"/>, not by its name.
/// It holds every permission a role can hold, by definition, so none is stored: a permission a later phase registers is its own from the first start.
/// It can be renamed, but not deleted, and its permissions can't be changed.
/// </para>
/// <para>
/// A role's permissions come from the catalog, without those every user holds (<c>EveryUser</c>): the handler passes the names a role can hold,
/// <c>catalog</c> below, and a request validator has already refused any other, so one here is a bug and throws. So do a name and a description
/// that break their rules. A rule that needs stored state returns an <see cref="Error"/>: the handler reads whether the name is taken
/// under the tenant's roles lock and passes it in.
/// </para>
/// <para>A change that changes nothing raises nothing.</para>
/// </remarks>
internal sealed class Role : AggregateRoot, ITenantOwned
{
    public const int NameMaxLength = 100;

    public const int DescriptionMaxLength = 500;

    public const int TemplateKeyMaxLength = 50;

    /// <summary>Tenant Admin's template key, which the code knows it by (ADR-0028 asks for a fixed key, and the Phase 1 spec names it).</summary>
    public const string TenantAdminKey = "tenant_admin";

    // For EF Core.
    private Role()
    {
    }

    public RoleId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>1 to 100 characters on one line, trimmed: unique in the tenant, whatever the case of its ASCII letters (<see cref="NameKey"/>).</summary>
    public string Name { get; private set; } = null!;

    /// <summary>Up to 500 characters on one line, trimmed. It may be empty.</summary>
    public string Description { get; private set; } = null!;

    /// <summary>
    /// The permissions stored for the role, in the ordinal order of their names, each once. Empty for Tenant Admin, which stores none:
    /// what a role gives is <see cref="HeldPermissions"/>.
    /// </summary>
    public IReadOnlyList<string> Permissions { get; private set; } = [];

    /// <summary>
    /// The key of the template it came from (C3), such as <see cref="TenantAdminKey"/> or <c>auditor</c>, or <see langword="null"/> for a role the tenant created.
    /// It never changes: a copy keeps it whatever the tenant changes, and gets its template's new permissions (<see cref="AddTemplatePermissions"/>).
    /// </summary>
    public string? TemplateKey { get; private set; }

    /// <summary>
    /// Whether it's Tenant Admin, the one built-in role: the role whose template key is <see cref="TenantAdminKey"/>, which a unique index keeps
    /// to one per tenant. It's not stored apart, so the key and the flag can't disagree.
    /// </summary>
    public bool IsBuiltIn => TemplateKey == TenantAdminKey;

    /// <summary>Creates a role of the tenant's, without a template key, and raises <see cref="RoleCreated"/>.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="description">Its description, which may be empty.</param>
    /// <param name="permissions">The permissions it gives, in any order; a name given twice counts once. It may give none.</param>
    /// <param name="catalog">The permissions a role can hold: the catalog's, but those every user holds.</param>
    /// <param name="nameTaken">Whether another role of the tenant has the name, whatever the case of its ASCII letters.</param>
    /// <param name="createdBy">The user who creates it.</param>
    /// <param name="createdAt">When they create it.</param>
    /// <exception cref="ArgumentException">The name or the description breaks its rule, or a permission isn't in <paramref name="catalog"/>.</exception>
    public static Result<Role> Create(
        string name,
        string description,
        IEnumerable<string> permissions,
        IReadOnlyCollection<string> catalog,
        bool nameTaken,
        UserId createdBy,
        DateTimeOffset createdAt)
    {
        var (validName, validDescription) = (ValidName(name), ValidDescription(description));
        var validPermissions = ValidPermissions(permissions, catalog);
        if (nameTaken)
        {
            return AccessErrors.RoleNameTaken;
        }

        var role = new Role
        {
            Id = RoleId.New(),
            Name = validName,
            Description = validDescription,
            Permissions = validPermissions,
        };
        role.Raise(new RoleCreated(role.Id, role.Details(catalog), TemplateKey: null, createdBy, createdAt));
        return role;
    }

    /// <summary>
    /// Creates the tenant's Tenant Admin, which holds every permission of <paramref name="catalog"/> and stores none, and raises <see cref="RoleCreated"/>.
    /// Giving a tenant its default roles calls it once (task C3): a second one would break the unique template key.
    /// </summary>
    /// <remarks>
    /// Like the endpoints, the caller first takes the tenant's roles lock (<c>LockRolesAsync</c>) and reads <paramref name="nameTaken"/> under it
    /// (<c>IsRoleNameTakenAsync</c>): otherwise a user creating a role of the same name at the same moment meets the unique index, as a 500.
    /// </remarks>
    /// <param name="name">Its name, in the tenant's language.</param>
    /// <param name="description">Its description, which may be empty.</param>
    /// <param name="catalog">The permissions a role can hold, which the event lists as Tenant Admin's.</param>
    /// <param name="nameTaken">Whether another role of the tenant has the name, whatever the case of its ASCII letters.</param>
    /// <param name="createdBy">The user who creates it, or <see langword="null"/> when SGC itself does.</param>
    /// <param name="createdAt">When it's created.</param>
    /// <exception cref="ArgumentException">The name or the description breaks its rule.</exception>
    public static Result<Role> CreateTenantAdmin(
        string name, string description, IReadOnlyCollection<string> catalog, bool nameTaken, UserId? createdBy, DateTimeOffset createdAt)
    {
        var (validName, validDescription) = (ValidName(name), ValidDescription(description));
        ArgumentNullException.ThrowIfNull(catalog);
        if (nameTaken)
        {
            return AccessErrors.RoleNameTaken;
        }

        var role = new Role
        {
            Id = RoleId.New(),
            Name = validName,
            Description = validDescription,
            TemplateKey = TenantAdminKey,
        };
        role.Raise(new RoleCreated(role.Id, role.Details(catalog), TenantAdminKey, createdBy, createdAt));
        return role;
    }

    /// <summary>
    /// Creates a tenant's copy of <paramref name="template"/>, which carries its key, with its permissions, and raises <see cref="RoleCreated"/>
    /// with no actor: SGC itself creates it, as it gives a tenant its default roles (task C3). The copy is a role like any other: the tenant may
    /// rename it, change its permissions or delete it.
    /// </summary>
    /// <param name="template">The template, other than Tenant Admin's.</param>
    /// <param name="locale">The tenant's default language, whose name and description the copy gets.</param>
    /// <param name="catalog">The permissions a role can hold: the catalog's, but those every user holds.</param>
    /// <param name="nameTaken">Whether another role of the tenant has the template's name, whatever the case of its ASCII letters.</param>
    /// <param name="createdAt">When it's created.</param>
    /// <exception cref="ArgumentException">
    /// The template is Tenant Admin's, its key is too long, its texts break a role's rules, or a permission isn't in <paramref name="catalog"/>.
    /// </exception>
    public static Result<Role> CreateFromTemplate(
        RoleTemplate template, string locale, IReadOnlyCollection<string> catalog, bool nameTaken, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (template.Key is TenantAdminKey || template.Key.Length is 0 or > TemplateKeyMaxLength)
        {
            throw new ArgumentException($"A copy's template key has 1 to {TemplateKeyMaxLength} characters, and isn't Tenant Admin's.", nameof(template));
        }

        var text = template.TextIn(locale);
        var (validName, validDescription) = (ValidName(text.Name), ValidDescription(text.Description));
        var validPermissions = ValidPermissions(template.Permissions, catalog);
        if (nameTaken)
        {
            return AccessErrors.RoleNameTaken;
        }

        var role = new Role
        {
            Id = RoleId.New(),
            Name = validName,
            Description = validDescription,
            Permissions = validPermissions,
            TemplateKey = template.Key,
        };
        role.Raise(new RoleCreated(role.Id, role.Details(catalog), template.Key, CreatedBy: null, createdAt));
        return role;
    }

    /// <summary>
    /// Adds permissions that the role's template gained since it last gave the tenant its permissions (task C3), and raises <see cref="RoleChanged"/>
    /// with no actor: SGC itself changes it. The role keeps the rest as the tenant left it: its name, its description and the permissions
    /// an administrator gave or took away. Those it already holds change nothing, and raise nothing.
    /// </summary>
    /// <param name="permissions">The permissions the template gained.</param>
    /// <param name="catalog">The permissions a role can hold: the catalog's, but those every user holds.</param>
    /// <param name="changedAt">When it changes.</param>
    /// <returns>Whether it added any: <see langword="false"/> when the role holds them all already, such as an administrator gave them.</returns>
    /// <exception cref="ArgumentException">A permission isn't in <paramref name="catalog"/>.</exception>
    /// <exception cref="InvalidOperationException">The role is Tenant Admin, which holds every permission already, or carries no template key.</exception>
    public bool AddTemplatePermissions(IEnumerable<string> permissions, IReadOnlyCollection<string> catalog, DateTimeOffset changedAt)
    {
        if (IsBuiltIn || TemplateKey is null)
        {
            throw new InvalidOperationException("Only a template's copy gets its template's new permissions.");
        }

        var added = ValidPermissions(permissions, catalog).Except(Permissions, StringComparer.Ordinal).ToList();
        if (added.Count == 0)
        {
            return false;
        }

        var before = Details(catalog);
        Permissions = [.. Permissions.Union(added, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        Raise(new RoleChanged(Id, before, Details(catalog), ChangedBy: null, changedAt));
        return true;
    }

    /// <summary>
    /// The permissions the role gives, in the ordinal order of their names: Tenant Admin's are all of <paramref name="catalog"/>,
    /// any other role's are the ones stored for it.
    /// </summary>
    /// <param name="catalog">The permissions a role can hold: the catalog's, but those every user holds.</param>
    public IReadOnlyList<string> HeldPermissions(IReadOnlyCollection<string> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return IsBuiltIn ? [.. catalog.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] : Permissions;
    }

    /// <summary>Its name, description and the permissions it gives, as its audit facts carry them.</summary>
    public RoleDetails Details(IReadOnlyCollection<string> catalog) => new(Name, Description, HeldPermissions(catalog));

    /// <summary>
    /// Changes the name, the description and the permissions, and raises <see cref="RoleChanged"/> with them before and after.
    /// Values equal to the current ones, once trimmed and sorted, change nothing and raise nothing.
    /// Tenant Admin may change its name and description; its permissions can't change, so a request must give it the ones it holds.
    /// </summary>
    /// <param name="name">The new name.</param>
    /// <param name="description">The new description, which may be empty.</param>
    /// <param name="permissions">The permissions it gives from now on, in any order; a name given twice counts once.</param>
    /// <param name="catalog">The permissions a role can hold: the catalog's, but those every user holds.</param>
    /// <param name="stale">
    /// Whether the role changed since the user read it, which the handler reads under the tenant's roles lock: their change would undo someone else's.
    /// It doesn't matter when nothing changes, as when the user tries again after losing the answer to a change that was saved.
    /// </param>
    /// <param name="nameTaken">Whether another role of the tenant has the new name, whatever the case of its ASCII letters.</param>
    /// <param name="changedBy">The user who changes it.</param>
    /// <param name="changedAt">When they change it.</param>
    /// <exception cref="ArgumentException">The name or the description breaks its rule, or a permission isn't in <paramref name="catalog"/>.</exception>
    public Result Change(
        string name,
        string description,
        IEnumerable<string> permissions,
        IReadOnlyCollection<string> catalog,
        bool stale,
        bool nameTaken,
        UserId changedBy,
        DateTimeOffset changedAt)
    {
        var (validName, validDescription) = (ValidName(name), ValidDescription(description));
        var validPermissions = ValidPermissions(permissions, catalog);
        var before = Details(catalog);
        if (IsBuiltIn && !validPermissions.SequenceEqual(before.Permissions, StringComparer.Ordinal))
        {
            return AccessErrors.RolePermissionsFixed;
        }

        var after = new RoleDetails(validName, validDescription, IsBuiltIn ? before.Permissions : validPermissions);

        // Field by field, rather than RoleDetails' equality, which belongs to the event's contract.
        if (after.Name == before.Name && after.Description == before.Description && after.Permissions.SequenceEqual(before.Permissions, StringComparer.Ordinal))
        {
            return Result.Success();
        }

        if (stale)
        {
            return AccessErrors.RoleChangedConcurrently;
        }

        if (nameTaken)
        {
            return AccessErrors.RoleNameTaken;
        }

        (Name, Description) = (validName, validDescription);
        if (!IsBuiltIn)
        {
            Permissions = validPermissions;
        }

        Raise(new RoleChanged(Id, before, after, changedBy, changedAt));
        return Result.Success();
    }

    /// <summary>
    /// Raises <see cref="RoleDeleted"/>, before the handler removes the role. Tenant Admin can't be deleted, nor can a role that a role assignment
    /// points to, ended and revoked ones included (task C4; owner's decision, 2026-12-16).
    /// </summary>
    /// <param name="hasAssignments">Whether a role assignment points to it, which the handler reads under the tenant's roles lock.</param>
    /// <param name="deletedBy">The user who deletes it.</param>
    /// <param name="deletedAt">When they delete it.</param>
    public Result Delete(bool hasAssignments, UserId deletedBy, DateTimeOffset deletedAt)
    {
        if (IsBuiltIn)
        {
            return AccessErrors.RoleNotDeletable;
        }

        if (hasAssignments)
        {
            return AccessErrors.RoleHasAssignments;
        }

        Raise(new RoleDeleted(Id, new RoleDetails(Name, Description, Permissions), TemplateKey, deletedBy, deletedAt));
        return Result.Success();
    }

    /// <summary>
    /// The key two names that are the same share: the name with its ASCII letters in lowercase and its other characters as they are,
    /// as Postgres's <c>lower()</c> gives it under the <c>"C"</c> collation, whatever the database's own locale. <c>Auditeur</c> and <c>AUDITEUR</c>
    /// are the same name; <c>Équipe</c> and <c>équipe</c> aren't (owner's decision, 2026-12-15, as for email addresses).
    /// </summary>
    /// <param name="name">A name, trimmed.</param>
    public static string NameKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Create(name.Length, name, static (key, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                key[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] + ('a' - 'A')) : source[i];
            }
        });
    }

    /// <summary>
    /// Whether <paramref name="text"/> has a control character (Unicode category Cc: NUL, tab, line breaks…).
    /// A name and a description are one line of text, and Postgres can't store a NUL.
    /// </summary>
    public static bool HasControlCharacter(string text) => text.Any(char.IsControl);

    private static string ValidName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var trimmed = name.Trim();
        return trimmed.Length is 0 or > NameMaxLength || HasControlCharacter(trimmed)
            ? throw new ArgumentException($"A role's name has 1 to {NameMaxLength} characters on one line, not counting spaces around it.", nameof(name))
            : trimmed;
    }

    private static string ValidDescription(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        var trimmed = description.Trim();
        return trimmed.Length > DescriptionMaxLength || HasControlCharacter(trimmed)
            ? throw new ArgumentException($"A role's description has at most {DescriptionMaxLength} characters on one line.", nameof(description))
            : trimmed;
    }

    private static string[] ValidPermissions(IEnumerable<string> permissions, IReadOnlyCollection<string> catalog)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(catalog);
        var valid = permissions.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return valid.FirstOrDefault(permission => !catalog.Contains(permission, StringComparer.Ordinal)) is { } unknown
            ? throw new ArgumentException($"'{unknown}' isn't a permission a role can hold.", nameof(permissions))
            : valid;
    }
}
