using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Audit.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Domain;

/// <summary>
/// The roles SGC gives every tenant (Phase 1 task C3, docs/vision.md's glossary): Tenant Admin, built in (ADR-0028), and the templates
/// whose editable copies a tenant starts from: Quality Manager, Author, Approver, Reader and Auditor.
/// </summary>
/// <remarks>
/// <para>
/// The names and descriptions are SGC's own texts, in each language of <see cref="Locales.Supported"/>, looked up by locale code: the runtime image
/// runs without culture data, so nothing here needs a <c>CultureInfo</c>. A copy gets the texts of the tenant's default language once, when it's created,
/// and keeps them: the tenant may rename it.
/// </para>
/// <para>
/// A template's key never changes once shipped: the copies carry it, and <c>role_template_grants</c> remembers what each template gave a tenant.
/// A permission added to a template reaches the existing copies at the next run of the step; a template removed from the list leaves its copies alone.
/// In Phase 1 only Auditor holds permissions; the other four get theirs with Phase 2's documents (spec, §1). Auditor gets <c>identity.users.read</c>
/// with task D6, which registers it.
/// </para>
/// </remarks>
internal sealed class RoleTemplates
{
    /// <summary>The templates SGC ships.</summary>
    public static RoleTemplates Default { get; } = new(
        new RoleTemplate(
            Role.TenantAdminKey,
            [],
            new Dictionary<string, RoleText>
            {
                [Locales.French] = new("Administrateur", "Détient toutes les permissions, y compris celles des versions à venir. Ne peut pas être supprimé."),
                [Locales.HaitianCreole] = new("Administratè", "Li gen tout pèmisyon yo, menm sa ki gen pou vini yo. Ou pa ka efase l."),
                [Locales.English] = new("Tenant Admin", "Holds every permission, including those of future versions. Can't be deleted."),
            }),
        [
            new RoleTemplate(
                "quality_manager",
                [],
                new Dictionary<string, RoleText>
                {
                    [Locales.French] = new("Responsable qualité", "Pilote le système documentaire : types de documents, circuits d'approbation, revues périodiques."),
                    [Locales.HaitianCreole] = new("Responsab kalite", "Li dirije sistèm dokiman yo : kalite dokiman, sikwi apwobasyon, revizyon peryodik."),
                    [Locales.English] = new("Quality Manager", "Runs the document system: document types, approval workflows, periodic reviews."),
                }),
            new RoleTemplate(
                "author",
                [],
                new Dictionary<string, RoleText>
                {
                    [Locales.French] = new("Auteur", "Rédige les procédures et les soumet à l'approbation."),
                    [Locales.HaitianCreole] = new("Otè", "Li ekri pwosedi yo epi li soumèt yo pou apwobasyon."),
                    [Locales.English] = new("Author", "Writes procedures and submits them for approval."),
                }),
            new RoleTemplate(
                "approver",
                [],
                new Dictionary<string, RoleText>
                {
                    [Locales.French] = new("Approbateur", "Examine et approuve les documents qui lui sont soumis."),
                    [Locales.HaitianCreole] = new("Apwobatè", "Li egzamine epi li apwouve dokiman yo voye ba li yo."),
                    [Locales.English] = new("Approver", "Reviews and approves the documents routed to them."),
                }),
            new RoleTemplate(
                "reader",
                [],
                new Dictionary<string, RoleText>
                {
                    [Locales.French] = new("Lecteur", "Lit les documents qui le concernent et en accuse réception."),
                    [Locales.HaitianCreole] = new("Lektè", "Li li dokiman ki konsène l yo epi li konfime li li yo."),
                    [Locales.English] = new("Reader", "Reads the documents that apply to them and acknowledges them."),
                }),
            new RoleTemplate(
                "auditor",
                [AuditPermissions.Read, AuditPermissions.Verify, AccessPermissions.RolesRead],
                new Dictionary<string, RoleText>
                {
                    [Locales.French] = new("Auditeur", "Consulte le journal d'audit, les rôles et les utilisateurs, sans rien modifier."),
                    [Locales.HaitianCreole] = new("Oditè", "Li konsilte jounal odit la, wòl yo ak itilizatè yo, san li pa chanje anyen."),
                    [Locales.English] = new("Auditor", "Reads the audit log, the roles and the users, without changing anything."),
                }),
        ]);

    /// <summary>Templates other than <see cref="Default"/>: the tests' later releases, which add a permission, a template, or remove one.</summary>
    /// <exception cref="ArgumentException">
    /// A key is used twice, a copy uses Tenant Admin's, or two templates have the same name in a language, whatever the case of its ASCII letters:
    /// the step would create both in one save, which the roles' unique index refuses.
    /// </exception>
    public RoleTemplates(RoleTemplate tenantAdmin, IReadOnlyList<RoleTemplate> copies)
    {
        ArgumentNullException.ThrowIfNull(tenantAdmin);
        ArgumentNullException.ThrowIfNull(copies);
        if (tenantAdmin.Key != Role.TenantAdminKey || tenantAdmin.Permissions.Count != 0)
        {
            throw new ArgumentException($"Tenant Admin's template has the key '{Role.TenantAdminKey}' and lists no permission: it holds them all.", nameof(tenantAdmin));
        }

        if (copies.Select(copy => copy.Key).Append(tenantAdmin.Key).Distinct(StringComparer.Ordinal).Count() != copies.Count + 1)
        {
            throw new ArgumentException("Each template has a key of its own.", nameof(copies));
        }

        var names = copies.Prepend(tenantAdmin).SelectMany(template => template.Texts.Select(text => (Locale: text.Key, Key: Role.NameKey(text.Value.Name.Trim()))));
        if (names.GroupBy(name => name).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("In each language, each template has a name of its own, whatever the case of its ASCII letters.", nameof(copies));
        }

        (TenantAdmin, Copies) = (tenantAdmin, copies);
    }

    /// <summary>Tenant Admin's names and descriptions. It lists no permission: it holds the catalog's.</summary>
    public RoleTemplate TenantAdmin { get; }

    /// <summary>The templates a tenant gets an editable copy of, in the order the step creates them.</summary>
    public IReadOnlyList<RoleTemplate> Copies { get; }
}

/// <summary>A role SGC gives every tenant.</summary>
/// <param name="Key">Its template key, which its copies carry: lowercase letters and underscores, at most <see cref="Role.TemplateKeyMaxLength"/> characters.</param>
/// <param name="Permissions">The permissions a copy gets, each in the catalog and none that every user holds.</param>
/// <param name="Texts">Its name and description in each language of <see cref="Locales.Supported"/>, by locale code.</param>
internal sealed record RoleTemplate(string Key, IReadOnlyList<string> Permissions, IReadOnlyDictionary<string, RoleText> Texts)
{
    /// <summary>Its name and description in <paramref name="locale"/>, a code of <see cref="Locales.Supported"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="locale"/> isn't one SGC has.</exception>
    public RoleText TextIn(string locale) =>
        Texts.TryGetValue(locale, out var text) ? text : throw new ArgumentException($"SGC has no texts in '{locale}'.", nameof(locale));
}

/// <summary>A template's name and description in one language.</summary>
internal sealed record RoleText(string Name, string Description);
