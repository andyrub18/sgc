using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Access.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Tests.Domain;

/// <summary>
/// The rules of a role (task C2): what each write changes, the fact it raises, and what it refuses. Tenant Admin (ADR-0028) holds the catalog,
/// whatever it is when asked, and stores nothing.
/// </summary>
public sealed class RoleTests
{
    private const string Read = "access.roles.read";

    private const string Manage = "access.roles.manage";

    private const string Assign = "access.assignments.manage";

    private static readonly DateTimeOffset _at = new(2026, 12, 15, 15, 30, 0, TimeSpan.Zero);

    private static readonly string[] _catalog = [Read, Manage, Assign];

    private readonly UserId _admin = UserId.New();

    // Create

    [Fact]
    public void Create_TrimsTheNameAndTheDescription_StoresThePermissionsSortedOnce_AndRaisesItsCreation()
    {
        var role = Created(" Auditeur\t", "  Lit les rôles ", [Read, Manage, Read]);

        Assert.Equal(("Auditeur", "Lit les rôles"), (role.Name, role.Description));
        Assert.Equal([Manage, Read], role.Permissions);
        Assert.Equal([Manage, Read], role.HeldPermissions(_catalog));
        Assert.Null(role.TemplateKey);
        Assert.False(role.IsBuiltIn);
        var created = Assert.IsType<RoleCreated>(Assert.Single(Events(role)));
        Assert.Equal(new RoleCreated(role.Id, new RoleDetails("Auditeur", "Lit les rôles", [Manage, Read]), null, _admin, _at) { FactId = created.FactId }, created);
    }

    [Fact]
    public void Create_TakesAnEmptyDescriptionAndNoPermission()
    {
        var role = Created("Lecteur", " ", []);

        Assert.Equal(("Lecteur", ""), (role.Name, role.Description));
        Assert.Empty(role.Permissions);
    }

    [Fact]
    public void Create_WhenTheNameIsTaken_ReturnsNameTaken_AndCreatesNothing()
    {
        var created = Role.Create("Auditeur", "", [Read], _catalog, nameTaken: true, _admin, _at);

        Assert.Equal(AccessErrors.RoleNameTaken, created.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Audit\neur")]
    [InlineData("Audit\u0000eur")]
    public void Create_WithANameThatBreaksItsRule_Throws(string name)
    {
        Assert.Throws<ArgumentException>(() => Role.Create(name, "", [], _catalog, nameTaken: false, _admin, _at));
    }

    [Fact]
    public void Create_WithANameOrADescriptionTooLong_Throws_ButTheLongestPass()
    {
        Assert.Throws<ArgumentException>(() => Role.Create(new string('n', 101), "", [], _catalog, nameTaken: false, _admin, _at));
        Assert.Throws<ArgumentException>(() => Role.Create("N", new string('d', 501), [], _catalog, nameTaken: false, _admin, _at));
        Assert.True(Role.Create($" {new string('n', 100)} ", $" {new string('d', 500)} ", [], _catalog, nameTaken: false, _admin, _at).IsSuccess);
    }

    [Fact]
    public void Create_WithADescriptionOnTwoLines_Throws()
    {
        Assert.Throws<ArgumentException>(() => Role.Create("N", "Une\nautre", [], _catalog, nameTaken: false, _admin, _at));
    }

    [Fact]
    public void Create_WithAPermissionOutsideTheCatalog_Throws()
    {
        // The validator refuses it first, with its index: here, it's a bug.
        Assert.Throws<ArgumentException>(() => Role.Create("N", "", [Read, "documents.read"], _catalog, nameTaken: false, _admin, _at));
        Assert.Throws<ArgumentException>(() => Role.Create("N", "", ["ACCESS.ROLES.READ"], _catalog, nameTaken: false, _admin, _at));
    }

    // Tenant Admin

    [Fact]
    public void CreateTenantAdmin_HasTheFixedKey_StoresNoPermission_AndTheFactListsTheCatalog()
    {
        var admin = TenantAdmin();

        Assert.Equal(("Administrateur", "tenant_admin", true), (admin.Name, admin.TemplateKey, admin.IsBuiltIn));
        Assert.Empty(admin.Permissions);
        var created = Assert.IsType<RoleCreated>(Assert.Single(Events(admin)));
        Assert.Equal(
            new RoleCreated(admin.Id, new RoleDetails("Administrateur", "Tout", [Assign, Manage, Read]), "tenant_admin", null, _at) { FactId = created.FactId },
            created);
    }

    [Fact]
    public void CreateTenantAdmin_WhenTheNameIsTaken_ReturnsNameTaken()
    {
        Assert.Equal(AccessErrors.RoleNameTaken, Role.CreateTenantAdmin("Administrateur", "", _catalog, nameTaken: true, null, _at).Error);
    }

    [Fact]
    public void TenantAdmin_HoldsTheWholeCatalog_AsItIsWhenAsked_IncludingAPermissionRegisteredAfterIt()
    {
        var admin = TenantAdmin();

        // A later phase registers documents.read: no migration, no write, Tenant Admin holds it.
        Assert.Equal([Assign, Manage, Read], admin.HeldPermissions(_catalog));
        Assert.Equal([Assign, Manage, Read, "documents.read"], admin.HeldPermissions([.. _catalog, "documents.read"]));
        Assert.Empty(admin.Permissions);
    }

    [Fact]
    public void ARolesHeldPermissions_AreTheStoredOnes_WhateverTheCatalog()
    {
        var role = Created("Auditeur", "", [Read]);

        Assert.Equal([Read], role.HeldPermissions([.. _catalog, "documents.read"]));
    }

    // Change

    [Fact]
    public void Change_ChangesTheDetails_AndRaisesThemBeforeAndAfter()
    {
        var role = Fresh(Created("Auditeur", "Lit", [Read]));

        var changed = role.Change(" Gestionnaire ", " Gère les rôles ", [Read, Manage, Manage], _catalog, stale: false, nameTaken: false, _admin, _at);

        Assert.True(changed.IsSuccess);
        Assert.Equal(("Gestionnaire", "Gère les rôles"), (role.Name, role.Description));
        Assert.Equal([Manage, Read], role.Permissions);
        var fact = Assert.IsType<RoleChanged>(Assert.Single(Events(role)));
        Assert.Equal(
            new RoleChanged(
                role.Id, new RoleDetails("Auditeur", "Lit", [Read]), new RoleDetails("Gestionnaire", "Gère les rôles", [Manage, Read]), _admin, _at)
            { FactId = fact.FactId },
            fact);
    }

    [Fact]
    public void Change_CanTakeEveryPermissionAway()
    {
        var role = Fresh(Created("Auditeur", "", [Read, Manage]));

        Assert.True(role.Change("Auditeur", "", [], _catalog, stale: false, nameTaken: false, _admin, _at).IsSuccess);

        Assert.Empty(role.Permissions);
        var fact = Assert.IsType<RoleChanged>(Assert.Single(Events(role)));
        Assert.Equal([Manage, Read], fact.Before.Permissions);
        Assert.Empty(fact.After.Permissions);
    }

    [Fact]
    public void Change_ToTheSameValues_OnceTrimmedAndSorted_ChangesNothingAndRaisesNothing_EvenIfTheNameLooksTaken()
    {
        var role = Fresh(Created("Auditeur", "Lit", [Read, Manage]));

        // The handler's name check excludes the role itself, but a no-op never reaches it anyway.
        var changed = role.Change(" Auditeur ", "Lit ", [Read, Manage, Read], _catalog, stale: false, nameTaken: true, _admin, _at);

        Assert.True(changed.IsSuccess);
        Assert.Empty(Events(role));
    }

    [Fact]
    public void Change_ToATakenName_ReturnsNameTaken_AndChangesNothing()
    {
        var role = Fresh(Created("Auditeur", "Lit", [Read]));

        var changed = role.Change("Gestionnaire", "Lit", [Read, Manage], _catalog, stale: false, nameTaken: true, _admin, _at);

        Assert.Equal(AccessErrors.RoleNameTaken, changed.Error);
        Assert.Equal(("Auditeur", "Lit"), (role.Name, role.Description));
        Assert.Equal([Read], role.Permissions);
        Assert.Empty(Events(role));
    }

    [Fact]
    public void Change_OfARoleThatChangedSinceItWasRead_ReturnsConcurrentChange_WhateverTheName_AndChangesNothing()
    {
        var role = Fresh(Created("Auditeur", "Lit", [Read]));

        Assert.Equal(AccessErrors.RoleChangedConcurrently, role.Change("Gestionnaire", "Lit", [Read], _catalog, stale: true, nameTaken: false, _admin, _at).Error);
        Assert.Equal(AccessErrors.RoleChangedConcurrently, role.Change("Gestionnaire", "Lit", [Read], _catalog, stale: true, nameTaken: true, _admin, _at).Error);

        Assert.Equal("Auditeur", role.Name);
        Assert.Empty(Events(role));
    }

    [Fact]
    public void Change_ToTheValuesTheRoleHas_Succeeds_EvenIfItChangedSinceItWasRead()
    {
        // The same request again, after the answer to the first was lost.
        var role = Fresh(Created("Auditeur", "Lit", [Read]));

        Assert.True(role.Change("Auditeur", "Lit", [Read], _catalog, stale: true, nameTaken: false, _admin, _at).IsSuccess);
        Assert.Empty(Events(role));
    }

    [Fact]
    public void Change_OfTenantAdmin_RenamesIt_WhenTheRequestGivesThePermissionsItHolds()
    {
        var admin = Fresh(TenantAdmin());

        var changed = admin.Change("Direction", "Toute la banque", [Read, Assign, Manage], _catalog, stale: false, nameTaken: false, _admin, _at);

        Assert.True(changed.IsSuccess);
        Assert.Equal(("Direction", "Toute la banque"), (admin.Name, admin.Description));
        Assert.Empty(admin.Permissions);
        var fact = Assert.IsType<RoleChanged>(Assert.Single(Events(admin)));
        Assert.Equal(new RoleDetails("Administrateur", "Tout", [Assign, Manage, Read]), fact.Before);
        Assert.Equal(new RoleDetails("Direction", "Toute la banque", [Assign, Manage, Read]), fact.After);
    }

    [Fact]
    public void Change_OfTenantAdminsPermissions_ReturnsPermissionsFixed_AndChangesNothing()
    {
        var admin = Fresh(TenantAdmin());

        Assert.Equal(AccessErrors.RolePermissionsFixed, admin.Change("Direction", "Tout", [Read, Manage], _catalog, stale: false, nameTaken: false, _admin, _at).Error);
        Assert.Equal(AccessErrors.RolePermissionsFixed, admin.Change("Direction", "Tout", [], _catalog, stale: false, nameTaken: false, _admin, _at).Error);

        Assert.Equal("Administrateur", admin.Name);
        Assert.Empty(Events(admin));
    }

    [Fact]
    public void Change_OfTenantAdmin_RefusesItsPermissions_BeforeLookingAtTheName()
    {
        var admin = Fresh(TenantAdmin());

        Assert.Equal(AccessErrors.RolePermissionsFixed, admin.Change("Direction", "Tout", [Read], _catalog, stale: false, nameTaken: true, _admin, _at).Error);
    }

    [Fact]
    public void Change_WithAPermissionOutsideTheCatalog_Throws()
    {
        var role = Created("Auditeur", "", [Read]);

        Assert.Throws<ArgumentException>(() => role.Change("Auditeur", "", ["documents.read"], _catalog, stale: false, nameTaken: false, _admin, _at));
    }

    // Delete

    [Fact]
    public void Delete_RaisesItsDeletion_WithItsLastDetails()
    {
        var role = Fresh(Created("Auditeur", "Lit", [Read, Manage]));

        Assert.True(role.Delete(hasAssignments: false, _admin, _at).IsSuccess);

        var deleted = Assert.IsType<RoleDeleted>(Assert.Single(Events(role)));
        Assert.Equal(new RoleDeleted(role.Id, new RoleDetails("Auditeur", "Lit", [Manage, Read]), null, _admin, _at) { FactId = deleted.FactId }, deleted);
    }

    [Fact]
    public void Delete_OfTenantAdmin_ReturnsNotDeletable_AndRaisesNothing()
    {
        var admin = Fresh(TenantAdmin());

        Assert.Equal(AccessErrors.RoleNotDeletable, admin.Delete(hasAssignments: false, _admin, _at).Error);
        Assert.Empty(Events(admin));
    }

    [Fact]
    public void Delete_WhenARoleAssignmentPointsToIt_ReturnsHasAssignments_AndRaisesNothing()
    {
        var role = Fresh(Created("Auditeur", "Lit", [Read]));

        Assert.Equal(AccessErrors.RoleHasAssignments, role.Delete(hasAssignments: true, _admin, _at).Error);
        Assert.Empty(Events(role));
    }

    // Template copies (C3)

    [Fact]
    public void CreateFromTemplate_CarriesItsKey_TakesTheTextsOfTheLocale_AndRaisesItsCreationWithNoActor()
    {
        var copy = RoleFromTemplate(Template("auditor", Read, Manage), "ht");

        Assert.Equal(("Oditè", "Li li", "auditor", false), (copy.Name, copy.Description, copy.TemplateKey, copy.IsBuiltIn));
        Assert.Equal([Manage, Read], copy.Permissions);
        var created = Assert.IsType<RoleCreated>(Assert.Single(Events(copy)));
        Assert.Equal(new RoleCreated(copy.Id, new RoleDetails("Oditè", "Li li", [Manage, Read]), "auditor", null, _at) { FactId = created.FactId }, created);
    }

    [Fact]
    public void CreateFromTemplate_WhenTheNameIsTaken_ReturnsNameTaken()
    {
        Assert.Equal(AccessErrors.RoleNameTaken, Role.CreateFromTemplate(Template("auditor"), "fr", _catalog, nameTaken: true, _at).Error);
    }

    [Fact]
    public void CreateFromTemplate_OfTenantAdmin_OrWithAPermissionOutsideTheCatalog_OrAnUnknownLocale_Throws()
    {
        Assert.Throws<ArgumentException>(() => Role.CreateFromTemplate(Template("tenant_admin"), "fr", _catalog, nameTaken: false, _at));
        Assert.Throws<ArgumentException>(() => Role.CreateFromTemplate(Template("auditor", "documents.read"), "fr", _catalog, nameTaken: false, _at));
        Assert.Throws<ArgumentException>(() => Role.CreateFromTemplate(Template(new string('k', 51)), "fr", _catalog, nameTaken: false, _at));
        Assert.Throws<ArgumentException>(() => Role.CreateFromTemplate(Template("auditor"), "de", _catalog, nameTaken: false, _at));
    }

    [Fact]
    public void ACopy_IsARoleLikeAnyOther_ThatTheTenantMayChangeOrDelete_AndItKeepsItsKey()
    {
        var copy = Fresh(RoleFromTemplate(Template("auditor", Read), "fr"));

        Assert.True(copy.Change("Contrôle interne", "", [Read, Manage], _catalog, stale: false, nameTaken: false, _admin, _at).IsSuccess);
        Assert.Equal("auditor", copy.TemplateKey);
        Assert.True(copy.Delete(hasAssignments: false, _admin, _at).IsSuccess);
    }

    [Fact]
    public void AddTemplatePermissions_AddsOnlyThoseItLacks_KeepsWhatTheTenantChanged_AndRaisesTheChangeWithNoActor()
    {
        // The tenant renamed its copy, took Read away and gave it Manage; the template then gains Assign, and lists Manage too.
        var copy = RoleFromTemplate(Template("auditor", Read), "fr");
        copy.Change("Contrôle interne", "Le nôtre", [Manage], _catalog, stale: false, nameTaken: false, _admin, _at);
        copy = Fresh(copy);

        Assert.True(copy.AddTemplatePermissions([Assign, Manage], _catalog, _at));

        Assert.Equal(("Contrôle interne", "Le nôtre"), (copy.Name, copy.Description));
        Assert.Equal([Assign, Manage], copy.Permissions);
        var changed = Assert.IsType<RoleChanged>(Assert.Single(Events(copy)));
        Assert.Equal(
            new RoleChanged(
                copy.Id, new RoleDetails("Contrôle interne", "Le nôtre", [Manage]), new RoleDetails("Contrôle interne", "Le nôtre", [Assign, Manage]), null, _at)
            { FactId = changed.FactId },
            changed);
    }

    [Fact]
    public void AddTemplatePermissions_ThatTheCopyHolds_ChangeNothingAndRaiseNothing()
    {
        var copy = Fresh(RoleFromTemplate(Template("auditor", Read, Manage), "fr"));

        Assert.False(copy.AddTemplatePermissions([Read], _catalog, _at));
        Assert.False(copy.AddTemplatePermissions([], _catalog, _at));

        Assert.Equal([Manage, Read], copy.Permissions);
        Assert.Empty(Events(copy));
    }

    [Fact]
    public void AddTemplatePermissions_ToTenantAdmin_OrToARoleWithoutATemplate_OrOutsideTheCatalog_Throws()
    {
        var copy = RoleFromTemplate(Template("auditor"), "fr");

        Assert.Throws<InvalidOperationException>(() => TenantAdmin().AddTemplatePermissions([Read], _catalog, _at));
        Assert.Throws<InvalidOperationException>(() => Created("Auditeur", "", []).AddTemplatePermissions([Read], _catalog, _at));
        Assert.Throws<ArgumentException>(() => copy.AddTemplatePermissions(["documents.read"], _catalog, _at));
    }

    // Names

    [Theory]
    [InlineData("Auditeur", "auditeur")]
    [InlineData("AUDITEUR", "auditeur")]
    [InlineData("Équipe", "Équipe")] // only ASCII letters fold (owner's decision, 2026-12-15)
    [InlineData("ÉQUIPE QA", "Équipe qa")]
    [InlineData("İstanbul", "İstanbul")] // not the Turkish dotted I either
    [InlineData("\u212Aelvin", "\u212Aelvin")] // U+212A KELVIN SIGN stays, as lower(… COLLATE "C") keeps it
    public void NameKey_LowersAsciiLettersOnly(string name, string key)
    {
        Assert.Equal(key, Role.NameKey(name));
    }

    private Role Created(string name, string description, string[] permissions) =>
        Role.Create(name, description, permissions, _catalog, nameTaken: false, _admin, _at).Value;

    private static Role RoleFromTemplate(RoleTemplate template, string locale) =>
        Role.CreateFromTemplate(template, locale, _catalog, nameTaken: false, _at).Value;

    private static RoleTemplate Template(string key, params string[] permissions) =>
        new(key, permissions, new Dictionary<string, RoleText> { ["fr"] = new("Auditeur", "Lit"), ["ht"] = new(" Oditè ", "Li li") });

    private static Role TenantAdmin() => Role.CreateTenantAdmin("Administrateur", "Tout", _catalog, nameTaken: false, createdBy: null, _at).Value;

    private static Role Fresh(Role role)
    {
        ((IHasIntegrationEvents)role).ClearIntegrationEvents();
        return role;
    }

    private static IReadOnlyList<IIntegrationEvent> Events(Role role) => ((IHasIntegrationEvents)role).IntegrationEvents;
}
