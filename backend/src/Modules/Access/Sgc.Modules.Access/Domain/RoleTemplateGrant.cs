using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Domain;

/// <summary>
/// What a template has given a tenant (Phase 1 task C3): that its copy was created, and every permission the template has given it so far.
/// The default roles' step reads it to give a copy only the permissions its template gained since, and never to create a copy twice.
/// </summary>
/// <remarks>
/// <para>
/// It outlives the copy: a tenant that deleted the copy doesn't get it back, and a permission an administrator took away from the copy isn't given again
/// (project owner, 2026-12-15). It isn't a decision anyone makes, so it raises no audit fact: the copy's own facts record what changed.
/// </para>
/// <para>Tenant Admin has none: it holds every permission by definition, and can't be deleted.</para>
/// </remarks>
internal sealed class RoleTemplateGrant : ITenantOwned
{
    // For EF Core.
    private RoleTemplateGrant()
    {
    }

    public Guid Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The template's key: one grant per template in a tenant.</summary>
    public string TemplateKey { get; private set; } = null!;

    /// <summary>The permissions the template has given the tenant, in the ordinal order of their names, each once.</summary>
    public IReadOnlyList<string> Permissions { get; private set; } = [];

    /// <summary>Records that <paramref name="template"/> gave the tenant its copy, with the template's permissions.</summary>
    public static RoleTemplateGrant Create(RoleTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return new RoleTemplateGrant { Id = Guid.CreateVersion7(), TemplateKey = template.Key, Permissions = Sorted(template.Permissions) };
    }

    /// <summary>The permissions <paramref name="template"/> lists that it hasn't given the tenant yet, in the ordinal order of their names.</summary>
    public IReadOnlyList<string> NewPermissions(RoleTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return Sorted(template.Permissions.Except(Permissions, StringComparer.Ordinal));
    }

    /// <summary>
    /// Records that the template has now given its permissions, without forgetting those it gave before: one a template drops and lists again later
    /// isn't given twice.
    /// </summary>
    public void Record(RoleTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        if (template.Key != TemplateKey)
        {
            throw new ArgumentException($"The grant is the template '{TemplateKey}''s, not '{template.Key}''s.", nameof(template));
        }

        Permissions = Sorted(Permissions.Union(template.Permissions, StringComparer.Ordinal));
    }

    private static string[] Sorted(IEnumerable<string> permissions) => [.. permissions.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
