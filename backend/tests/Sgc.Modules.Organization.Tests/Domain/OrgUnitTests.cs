using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Domain;

/// <summary>The rules of an org unit (task B2): what each write changes, the fact it raises, and what it refuses.</summary>
public sealed class OrgUnitTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 12, 15, 30, 0, TimeSpan.Zero);

    private readonly UserId _admin = UserId.New();

    // Create

    [Fact]
    public void Create_AtTheTop_ReturnsAnActiveUnitWhosePathIsItsOwnId_AndRaisesItsCreation()
    {
        var unit = Created(parent: null, "DG", "Direction générale", "Direction");

        Assert.Null(unit.ParentId);
        Assert.Equal(OrgUnitPath.Root(unit.Id), unit.Path);
        Assert.Equal(("DG", "Direction générale", "Direction", OrgUnitStatus.Active), (unit.Code, unit.Name, unit.Type, unit.Status));
        var created = Assert.IsType<OrgUnitCreated>(Assert.Single(Events(unit)));
        Assert.Equal(new OrgUnitCreated(unit.Id, null, "DG", "Direction générale", "Direction", _admin, _at) { FactId = created.FactId }, created);
    }

    [Fact]
    public void Create_UnderAParent_HangsUnderItsPath_AndTheFactNamesTheParent()
    {
        var parent = Created(parent: null, "DG", "Direction générale", "Direction");

        var unit = Created(parent, "DRH", "Ressources humaines", "Direction");

        Assert.Equal(parent.Id, unit.ParentId);
        Assert.Equal(parent.Path.Child(unit.Id), unit.Path);
        var created = Assert.IsType<OrgUnitCreated>(Assert.Single(Events(unit)));
        Assert.Equal(new OrgUnitReference(parent.Id, "DG", "Direction générale"), created.Parent);
    }

    [Fact]
    public void Create_TrimsTheNameAndTheType_AndKeepsTheCodeAsTyped()
    {
        var unit = Created(parent: null, "Drh-2_b", "  Ressources humaines ", " Direction\t");

        Assert.Equal(("Drh-2_b", "Ressources humaines", "Direction"), (unit.Code, unit.Name, unit.Type));
    }

    [Fact]
    public void Create_GivesEachUnitItsOwnId()
    {
        Assert.NotEqual(Created(null, "A", "A", "T").Id, Created(null, "A", "A", "T").Id);
    }

    [Fact]
    public void Create_UnderAnArchivedParent_ReturnsParentArchived()
    {
        var parent = Archived(Created(null, "DG", "Direction générale", "Direction"));

        var result = OrgUnit.Create(parent, "DRH", "Ressources humaines", "Direction", codeTaken: false, _admin, _at);

        Assert.Equal(OrganizationErrors.ParentArchived, result.Error);
    }

    [Fact]
    public void Create_OnTheLastLevel_IsFine_AndUnderIt_ReturnsTooDeep()
    {
        // The messages of the code name the limit: change them with it.
        Assert.Equal(20, OrgUnit.MaxDepth);
        Assert.Contains(" 20 ", OrganizationErrors.TooDeep.Description, StringComparison.Ordinal);
        var last = Chain(OrgUnit.MaxDepth)[^1];

        var result = OrgUnit.Create(last, "TROP", "Trop bas", "Équipe", codeTaken: false, _admin, _at);

        Assert.Equal(20, last.Path.Depth);
        Assert.Equal(OrganizationErrors.TooDeep, result.Error);
    }

    [Fact]
    public void Create_WithATakenCode_ReturnsCodeTaken()
    {
        var result = OrgUnit.Create(null, "DG", "Direction générale", "Direction", codeTaken: true, _admin, _at);

        Assert.Equal(OrganizationErrors.CodeTaken, result.Error);
    }

    [Theory]
    [InlineData("", "Nom", "Type")]
    [InlineData("D G", "Nom", "Type")]
    [InlineData("DRH.2", "Nom", "Type")]
    [InlineData("DÉ", "Nom", "Type")] // letters are ASCII, so codes compare without case exactly
    [InlineData("A23456789012345678901234567890123", "Nom", "Type")] // 33 characters
    [InlineData("DG", "   ", "Type")]
    [InlineData("DG", "Nom\nsur deux lignes", "Type")]
    [InlineData("DG", "Nom", "")]
    [InlineData("DG", "Nom", "Ty\u0000pe")]
    public void Create_WithValuesAValidatorRefuses_Throws(string code, string name, string type)
    {
        // The request's validator refuses them first: reaching the domain with one is a bug.
        Assert.Throws<ArgumentException>(() => OrgUnit.Create(null, code, name, type, codeTaken: false, _admin, _at));
    }

    [Fact]
    public void Create_WithANameOrATypeOverItsLength_Throws()
    {
        Assert.Throws<ArgumentException>(() => OrgUnit.Create(null, "DG", new string('n', 151), "Type", codeTaken: false, _admin, _at));
        Assert.Throws<ArgumentException>(() => OrgUnit.Create(null, "DG", "Nom", new string('t', 51), codeTaken: false, _admin, _at));
        Assert.Equal(150, Created(null, "DG", new string('n', 150), new string('t', 50)).Name.Length);
    }

    // Change

    [Fact]
    public void Change_SetsTheNewValues_AndRaisesThemBeforeAndAfter()
    {
        var unit = Fresh(Created(null, "DRH", "Ressources humaines", "Direction"));
        var path = unit.Path;

        var result = unit.Change("RH", " Capital humain ", "Département", codeTaken: false, _admin, _at);

        Assert.True(result.IsSuccess);
        Assert.Equal(("RH", "Capital humain", "Département"), (unit.Code, unit.Name, unit.Type));
        Assert.Equal(path, unit.Path);
        var changed = Assert.IsType<OrgUnitChanged>(Assert.Single(Events(unit)));
        Assert.Equal(new OrgUnitDetails("DRH", "Ressources humaines", "Direction"), changed.Before);
        Assert.Equal(new OrgUnitDetails("RH", "Capital humain", "Département"), changed.After);
        Assert.Equal((unit.Id, _admin, _at), (changed.UnitId, changed.ChangedBy, changed.OccurredAt));
    }

    [Fact]
    public void Change_ToTheCurrentValuesOnceTrimmed_ChangesNothing_AndRaisesNothing_EvenWhenTheCodeLooksTaken()
    {
        var unit = Fresh(Created(null, "DRH", "Ressources humaines", "Direction"));

        var result = unit.Change("DRH", " Ressources humaines ", "Direction ", codeTaken: true, _admin, _at);

        Assert.True(result.IsSuccess);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Change_OfTheCodesCaseOnly_IsAChange()
    {
        var unit = Fresh(Created(null, "drh", "Ressources humaines", "Direction"));

        Assert.True(unit.Change("DRH", "Ressources humaines", "Direction", codeTaken: false, _admin, _at).IsSuccess);

        Assert.Equal("DRH", unit.Code);
        Assert.Single(Events(unit));
    }

    [Fact]
    public void Change_ToATakenCode_ReturnsCodeTaken_AndChangesNothing()
    {
        var unit = Fresh(Created(null, "DRH", "Ressources humaines", "Direction"));

        var result = unit.Change("DG", "Ressources humaines", "Direction", codeTaken: true, _admin, _at);

        Assert.Equal(OrganizationErrors.CodeTaken, result.Error);
        Assert.Equal("DRH", unit.Code);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Change_OfAnArchivedUnit_ReturnsUnitArchived()
    {
        var unit = Fresh(Archived(Created(null, "DRH", "Ressources humaines", "Direction")));

        var result = unit.Change("RH", "Capital humain", "Direction", codeTaken: false, _admin, _at);

        Assert.Equal(OrganizationErrors.UnitArchived, result.Error);
        Assert.Equal("DRH", unit.Code);
        Assert.Empty(Events(unit));
    }

    // Move

    [Fact]
    public void MoveUnder_AnotherUnit_TakesItsPath_AndRaisesTheParentBeforeAndAfter()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var finance = Created(null, "FIN", "Finances", "Direction");
        var payroll = Fresh(Created(hr, "PAIE", "Paie", "Service"));

        var result = payroll.MoveUnder(finance, hr, levelsBelow: 0, _admin, _at);

        Assert.True(result.IsSuccess);
        Assert.Equal(finance.Id, payroll.ParentId);
        Assert.Equal(finance.Path.Child(payroll.Id), payroll.Path);
        var moved = Assert.IsType<OrgUnitMoved>(Assert.Single(Events(payroll)));
        Assert.Equal(
            new OrgUnitMoved(payroll.Id, "Paie", hr.Reference(), finance.Reference(), _admin, _at) { FactId = moved.FactId }, moved);
    }

    [Fact]
    public void MoveUnder_Nothing_MakesItATopLevelUnit()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var payroll = Fresh(Created(hr, "PAIE", "Paie", "Service"));

        Assert.True(payroll.MoveUnder(null, hr, levelsBelow: 0, _admin, _at).IsSuccess);

        Assert.Null(payroll.ParentId);
        Assert.Equal(OrgUnitPath.Root(payroll.Id), payroll.Path);
        var moved = Assert.IsType<OrgUnitMoved>(Assert.Single(Events(payroll)));
        Assert.Equal((hr.Reference(), (OrgUnitReference?)null), (moved.Before, moved.After));
    }

    [Fact]
    public void MoveUnder_ATopLevelUnit_NamesNoParentBefore()
    {
        var hr = Fresh(Created(null, "RH", "Capital humain", "Direction"));
        var group = Created(null, "GRP", "Groupe", "Holding");

        Assert.True(hr.MoveUnder(group, null, levelsBelow: 0, _admin, _at).IsSuccess);

        var moved = Assert.IsType<OrgUnitMoved>(Assert.Single(Events(hr)));
        Assert.Equal(((OrgUnitReference?)null, group.Reference()), (moved.Before, moved.After));
    }

    [Fact]
    public void MoveUnder_TheCurrentParent_ChangesNothing_AndRaisesNothing()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var payroll = Fresh(Created(hr, "PAIE", "Paie", "Service"));
        var top = Fresh(Created(null, "FIN", "Finances", "Direction"));

        Assert.True(payroll.MoveUnder(hr, hr, levelsBelow: 0, _admin, _at).IsSuccess);
        Assert.True(top.MoveUnder(null, null, levelsBelow: 0, _admin, _at).IsSuccess);

        Assert.Empty(Events(payroll));
        Assert.Empty(Events(top));
        Assert.Equal(hr.Path.Child(payroll.Id), payroll.Path);
    }

    [Fact]
    public void MoveUnder_ItselfOrOneOfItsDescendants_ReturnsMoveIntoOwnSubtree()
    {
        var hr = Fresh(Created(null, "RH", "Capital humain", "Direction"));
        var payroll = Created(hr, "PAIE", "Paie", "Service");
        var team = Created(payroll, "PAIE-1", "Équipe 1", "Équipe");

        Assert.Equal(OrganizationErrors.MoveIntoOwnSubtree, hr.MoveUnder(hr, null, levelsBelow: 0, _admin, _at).Error);
        Assert.Equal(OrganizationErrors.MoveIntoOwnSubtree, hr.MoveUnder(payroll, null, levelsBelow: 0, _admin, _at).Error);
        Assert.Equal(OrganizationErrors.MoveIntoOwnSubtree, hr.MoveUnder(team, null, levelsBelow: 0, _admin, _at).Error);
        Assert.Null(hr.ParentId);
        Assert.Empty(Events(hr));
    }

    [Fact]
    public void MoveUnder_AnArchivedUnit_ReturnsParentArchived()
    {
        var hr = Fresh(Created(null, "RH", "Capital humain", "Direction"));
        var old = Archived(Created(null, "OLD", "Ancienne direction", "Direction"));

        Assert.Equal(OrganizationErrors.ParentArchived, hr.MoveUnder(old, null, levelsBelow: 0, _admin, _at).Error);
        Assert.Empty(Events(hr));
    }

    [Fact]
    public void MoveUnder_OfAnArchivedUnit_ReturnsUnitArchived()
    {
        var hr = Fresh(Archived(Created(null, "RH", "Capital humain", "Direction")));
        var group = Created(null, "GRP", "Groupe", "Holding");

        Assert.Equal(OrganizationErrors.UnitArchived, hr.MoveUnder(group, null, levelsBelow: 0, _admin, _at).Error);
        Assert.Empty(Events(hr));
    }

    [Fact]
    public void MoveUnder_GivenAnotherUnitAsTheCurrentParent_Throws()
    {
        // The handler loads the current parent by the unit's ParentId: another one is a bug, and the fact would name the wrong unit.
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var finance = Created(null, "FIN", "Finances", "Direction");
        var payroll = Created(hr, "PAIE", "Paie", "Service");

        Assert.Throws<ArgumentException>(() => payroll.MoveUnder(null, finance, levelsBelow: 0, _admin, _at));
        Assert.Throws<ArgumentException>(() => payroll.MoveUnder(finance, null, levelsBelow: 0, _admin, _at));
    }

    [Theory]
    [InlineData(19, 0, true)]
    [InlineData(20, 0, false)]
    [InlineData(17, 2, true)] // the unit on the 18th level, its lowest sub-units on the 20th
    [InlineData(18, 2, false)]
    public void MoveUnder_CountsTheLevelsOfItsSubUnits_AndPastTheLastReturnsTooDeep(int parentLevel, int levelsBelow, bool fits)
    {
        var hr = Fresh(Created(null, "RH", "Capital humain", "Direction"));
        var path = hr.Path;
        var parent = Chain(parentLevel)[^1];

        var result = hr.MoveUnder(parent, null, levelsBelow, _admin, _at);

        if (fits)
        {
            Assert.True(result.IsSuccess);
            Assert.Equal(parent.Path.Child(hr.Id), hr.Path);
            Assert.Single(Events(hr));
        }
        else
        {
            Assert.Equal(OrganizationErrors.TooDeep, result.Error);
            Assert.Equal((null, path), (hr.ParentId, hr.Path));
            Assert.Empty(Events(hr));
        }
    }

    // FollowParent (the import, B7)

    [Fact]
    public void FollowParent_AfterItsParentMoved_TakesThePathUnderIt_AndRaisesNothing()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var finance = Created(null, "FIN", "Finances", "Direction");
        var payroll = Fresh(Created(hr, "PAIE", "Paie", "Service"));
        Assert.True(hr.MoveUnder(finance, null, levelsBelow: 0, _admin, _at).IsSuccess);

        Assert.True(payroll.FollowParent(hr));

        Assert.Equal(finance.Path.Child(hr.Id).Child(payroll.Id), payroll.Path);
        Assert.Equal(hr.Id, payroll.ParentId);
        Assert.Empty(Events(payroll));
    }

    [Fact]
    public void FollowParent_WhenThePathIsAlreadyRight_ReturnsFalse()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var payroll = Created(hr, "PAIE", "Paie", "Service");

        Assert.False(payroll.FollowParent(hr));
        Assert.False(hr.FollowParent(null));
    }

    [Fact]
    public void FollowParent_ArchivedUnitsFollowToo()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var finance = Created(null, "FIN", "Finances", "Direction");
        var old = Archived(Created(hr, "OLD", "Ancien service", "Service"));
        Assert.True(hr.MoveUnder(finance, null, levelsBelow: 0, _admin, _at).IsSuccess);

        Assert.True(old.FollowParent(hr));
        Assert.Equal(hr.Path.Child(old.Id), old.Path);
    }

    [Fact]
    public void FollowParent_GivenAnotherUnitThanItsParent_Throws()
    {
        var hr = Created(null, "RH", "Capital humain", "Direction");
        var finance = Created(null, "FIN", "Finances", "Direction");
        var payroll = Created(hr, "PAIE", "Paie", "Service");

        Assert.Throws<ArgumentException>(() => payroll.FollowParent(finance));
        Assert.Throws<ArgumentException>(() => payroll.FollowParent(null));
        Assert.Throws<ArgumentException>(() => hr.FollowParent(finance));
    }

    // Archive

    [Fact]
    public void Archive_WithoutActiveSubUnits_ArchivesIt_AndRaisesItsCodeAndName()
    {
        var unit = Fresh(Created(null, "PAIE", "Paie", "Service"));

        Assert.True(unit.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);

        Assert.Equal(OrgUnitStatus.Archived, unit.Status);
        var archived = Assert.IsType<OrgUnitArchived>(Assert.Single(Events(unit)));
        Assert.Equal(new OrgUnitArchived(unit.Id, "PAIE", "Paie", _admin, _at) { FactId = archived.FactId }, archived);
    }

    [Fact]
    public void Archive_WithAnActiveSubUnit_ReturnsUnitNotEmpty()
    {
        var unit = Fresh(Created(null, "RH", "Capital humain", "Direction"));

        Assert.Equal(OrganizationErrors.UnitNotEmpty, unit.Archive(hasActiveSubUnit: true, hasActivePosition: false, _admin, _at).Error);
        Assert.Equal(OrgUnitStatus.Active, unit.Status);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Archive_OfAnArchivedUnit_ReturnsUnitArchived()
    {
        var unit = Fresh(Archived(Created(null, "PAIE", "Paie", "Service")));

        Assert.Equal(OrganizationErrors.UnitArchived, unit.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).Error);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Archive_WithAnActivePosition_ReturnsUnitHasPositions()
    {
        var unit = Fresh(Created(null, "PV", "Agence de Pétion-Ville", "Agence"));

        Assert.Equal(
            OrganizationErrors.UnitHasPositions, unit.Archive(hasActiveSubUnit: false, hasActivePosition: true, _admin, _at).Error);
        Assert.Equal(OrgUnitStatus.Active, unit.Status);
        Assert.Empty(Events(unit));
    }

    // Head

    [Fact]
    public void SetHead_ToOneOfItsPositions_MakesItTheHead_AndRaisesTheHeadBeforeAndAfter()
    {
        var unit = Fresh(Created(null, "PV", "Agence de Pétion-Ville", "Agence"));
        var director = PositionIn(unit, "DIR-PV", "Directrice d'agence");

        Assert.True(unit.SetHead(director, null, _admin, _at).IsSuccess);

        Assert.Equal(director.Id, unit.HeadPositionId);
        var changed = Assert.IsType<OrgUnitHeadChanged>(Assert.Single(Events(unit)));
        Assert.Equal(
            new OrgUnitHeadChanged(unit.Id, "Agence de Pétion-Ville", null, director.Reference(), _admin, _at) { FactId = changed.FactId }, changed);
    }

    [Fact]
    public void SetHead_ToAnotherPosition_ReplacesTheHead_AndToNothing_ClearsIt()
    {
        var unit = Created(null, "PV", "Agence de Pétion-Ville", "Agence");
        var director = PositionIn(unit, "DIR-PV", "Directrice d'agence");
        var deputy = PositionIn(unit, "ADJ-PV", "Directeur adjoint");
        Assert.True(unit.SetHead(director, null, _admin, _at).IsSuccess);
        Fresh(unit);

        Assert.True(unit.SetHead(deputy, director.Reference(), _admin, _at).IsSuccess);
        Assert.True(unit.SetHead(null, deputy.Reference(), _admin, _at).IsSuccess);

        Assert.Null(unit.HeadPositionId);
        Assert.Equal(
            [(director.Reference(), deputy.Reference()), (deputy.Reference(), null)],
            Events(unit).Cast<OrgUnitHeadChanged>().Select(changed => (changed.Before, changed.After)));
    }

    [Fact]
    public void SetHead_ToTheCurrentHead_ChangesNothing_AndRaisesNothing()
    {
        var unit = Created(null, "PV", "Agence de Pétion-Ville", "Agence");
        var director = PositionIn(unit, "DIR-PV", "Directrice d'agence");
        Assert.True(unit.SetHead(director, null, _admin, _at).IsSuccess);
        var headless = Fresh(Created(null, "CAP", "Agence du Cap-Haïtien", "Agence"));
        Fresh(unit);

        Assert.True(unit.SetHead(director, director.Reference(), _admin, _at).IsSuccess);
        Assert.True(headless.SetHead(null, null, _admin, _at).IsSuccess);

        Assert.Empty(Events(unit));
        Assert.Empty(Events(headless));
    }

    [Fact]
    public void SetHead_ToAPositionOfAnotherUnit_ReturnsHeadOutsideUnit()
    {
        var unit = Fresh(Created(null, "PV", "Agence de Pétion-Ville", "Agence"));
        var other = Created(null, "CAP", "Agence du Cap-Haïtien", "Agence");

        Assert.Equal(OrganizationErrors.HeadOutsideUnit, unit.SetHead(PositionIn(other, "DIR-CAP", "Directeur"), null, _admin, _at).Error);
        Assert.Null(unit.HeadPositionId);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void SetHead_ToAnArchivedPosition_ReturnsPositionArchived()
    {
        var unit = Fresh(Created(null, "PV", "Agence de Pétion-Ville", "Agence"));
        var old = PositionIn(unit, "OLD", "Ancien poste");
        Assert.True(old.Archive(unit, hasHolder: false, hasActiveReport: false, _admin, _at).IsSuccess);

        Assert.Equal(OrganizationErrors.PositionArchived, unit.SetHead(old, null, _admin, _at).Error);
    }

    [Fact]
    public void SetHead_OfAnArchivedUnit_ReturnsUnitArchived()
    {
        var unit = Fresh(Archived(Created(null, "OLD", "Ancienne agence", "Agence")));

        Assert.Equal(OrganizationErrors.UnitArchived, unit.SetHead(null, null, _admin, _at).Error);
    }

    [Fact]
    public void SetHead_GivenAnotherPositionAsTheCurrentHead_Throws()
    {
        var unit = Created(null, "PV", "Agence de Pétion-Ville", "Agence");
        var director = PositionIn(unit, "DIR-PV", "Directrice d'agence");

        Assert.Throws<ArgumentException>(() => unit.SetHead(null, director.Reference(), _admin, _at));
    }

    // Codes

    [Theory]
    [InlineData("A", true)]
    [InlineData("drh-2_B", true)]
    [InlineData("A2345678901234567890123456789012", true)] // 32 characters
    [InlineData("A23456789012345678901234567890123", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("D G", false)]
    [InlineData("ÉCOLE", false)]
    [InlineData("DG\n", false)]
    public void IsValidCode_TakesOneTo32AsciiLettersDigitsHyphensOrUnderscores_ForUnitsAndPositions(string? code, bool valid)
    {
        Assert.Equal(valid, OrgTextRules.IsValidCode(code));
    }

    private OrgUnit Created(OrgUnit? parent, string code, string name, string type) =>
        OrgUnit.Create(parent, code, name, type, codeTaken: false, _admin, _at).Value;

    // Units each under the one before, from the top.
    private List<OrgUnit> Chain(int levels)
    {
        var units = new List<OrgUnit>();
        for (var level = 1; level <= levels; level++)
        {
            units.Add(Created(units.LastOrDefault(), $"N{level}", $"Niveau {level}", "Direction"));
        }

        return units;
    }

    private Position PositionIn(OrgUnit unit, string code, string title) =>
        Position.Create(unit, code, title, null, codeTaken: false, _admin, _at).Value;

    private OrgUnit Archived(OrgUnit unit)
    {
        Assert.True(unit.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);
        return unit;
    }

    // As a unit loaded from the database: its earlier events are already published.
    private static OrgUnit Fresh(OrgUnit unit)
    {
        ((IHasIntegrationEvents)unit).ClearIntegrationEvents();
        return unit;
    }

    private static IReadOnlyList<IIntegrationEvent> Events(OrgUnit unit) => ((IHasIntegrationEvents)unit).IntegrationEvents;
}
