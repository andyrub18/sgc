using Sgc.Modules.Access.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Tests.Domain;

/// <summary>
/// The roles SGC gives every tenant (task C3): Tenant Admin and the five templates of the glossary, named in each of SGC's languages,
/// and in Phase 1 only Auditor with permissions. That every permission is in the real Host's catalog is <c>DevelopmentTenantSeedingTests</c>':
/// the Host runs the step when it starts.
/// </summary>
public sealed class RoleTemplatesTests
{
    private static readonly RoleTemplates _default = RoleTemplates.Default;

    [Fact]
    public void Default_IsTenantAdmin_AndTheFiveTemplatesOfTheGlossary_ByKey()
    {
        Assert.Equal("tenant_admin", _default.TenantAdmin.Key);
        Assert.Equal(["quality_manager", "author", "approver", "reader", "auditor"], _default.Copies.Select(template => template.Key));
    }

    [Fact]
    public void InPhase1_OnlyAuditorHoldsPermissions()
    {
        // Spec §1: the other four get theirs with Phase 2's documents. identity.users.read comes with D6, which registers it.
        Assert.Equal(
            [
                ("quality_manager", ""), ("author", ""), ("approver", ""), ("reader", ""),
                ("auditor", "audit.read audit.verify access.roles.read"),
            ],
            _default.Copies.Select(template => (template.Key, string.Join(' ', template.Permissions))));
        Assert.Empty(_default.TenantAdmin.Permissions);
    }

    [Fact]
    public void TheThreeLanguages_NameTheSameRoles_EachWithANameAndADescriptionARoleCanHave()
    {
        foreach (var template in _default.Copies.Prepend(_default.TenantAdmin))
        {
            Assert.Equal(Locales.Supported.Order(StringComparer.Ordinal), template.Texts.Keys.Order(StringComparer.Ordinal));
            Assert.All(template.Texts.Values, text =>
            {
                Assert.Equal(text.Name.Trim(), text.Name);
                Assert.InRange(text.Name.Length, 1, Role.NameMaxLength);
                Assert.InRange(text.Description.Length, 1, Role.DescriptionMaxLength);
                Assert.False(Role.HasControlCharacter(text.Name + text.Description));
            });
        }
    }

    [Fact]
    public void InEachLanguage_TheNamesAreDifferent_WhateverTheCaseOfTheirAsciiLetters()
    {
        foreach (var locale in Locales.Supported)
        {
            var names = _default.Copies.Prepend(_default.TenantAdmin).Select(template => Role.NameKey(template.TextIn(locale).Name)).ToList();
            Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void TheNames_AreLookedUpByLocaleCode()
    {
        var auditor = _default.Copies.Single(template => template.Key == "auditor");

        Assert.Equal(["Auditeur", "Oditè", "Auditor"], Locales.Supported.Select(locale => auditor.TextIn(locale).Name));
        Assert.Equal(["Administrateur", "Administratè", "Tenant Admin"], Locales.Supported.Select(locale => _default.TenantAdmin.TextIn(locale).Name));
        Assert.Throws<ArgumentException>(() => auditor.TextIn("fr-FR"));
        Assert.Throws<ArgumentException>(() => auditor.TextIn("es"));
    }

    [Fact]
    public void TheKeys_AreLowercaseLettersAndUnderscores_ThatFitTheColumn()
    {
        Assert.All(
            _default.Copies.Prepend(_default.TenantAdmin),
            template =>
            {
                Assert.InRange(template.Key.Length, 1, Role.TemplateKeyMaxLength);
                Assert.All(template.Key, character => Assert.True(character is (>= 'a' and <= 'z') or '_', template.Key));
            });
    }

    [Fact]
    public void TemplatesOfALaterRelease_RefuseAKeyUsedTwice_AndATenantAdminWithPermissions()
    {
        var reader = _default.Copies.Single(template => template.Key == "reader");

        Assert.Throws<ArgumentException>(() => new RoleTemplates(_default.TenantAdmin, [reader, reader]));
        Assert.Throws<ArgumentException>(() => new RoleTemplates(_default.TenantAdmin, [reader with { Key = "tenant_admin" }]));
        Assert.Throws<ArgumentException>(() => new RoleTemplates(_default.TenantAdmin with { Permissions = ["audit.read"] }, [reader]));
        Assert.Throws<ArgumentException>(() => new RoleTemplates(reader, [_default.TenantAdmin]));
    }

    [Fact]
    public void TemplatesOfALaterRelease_RefuseTwoTemplatesWithTheSameNameInALanguage_WhateverTheCaseOfItsAsciiLetters()
    {
        var reader = _default.Copies.Single(template => template.Key == "reader");
        var texts = new Dictionary<string, RoleText>(reader.Texts) { [Locales.English] = new("READER", "Another") };

        Assert.Throws<ArgumentException>(() => new RoleTemplates(_default.TenantAdmin, [reader, reader with { Key = "reviewer", Texts = texts }]));
    }
}
