using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Domain;

/// <summary>The rules of a position (task B3): what each write changes, the fact it raises, and what it refuses.</summary>
public sealed class PositionTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly UserId _admin = UserId.New();

    private readonly OrgUnit _branch;

    private readonly OrgUnit _otherBranch;

    public PositionTests()
    {
        _branch = Unit("PV", "Agence de Pétion-Ville");
        _otherBranch = Unit("CAP", "Agence du Cap-Haïtien");
    }

    // Create

    [Fact]
    public void Create_ReturnsAnActivePositionInTheUnit_AndRaisesItsCreation()
    {
        var position = Created(_branch, "DIR-PV", " Directrice d'agence ");

        Assert.Equal((_branch.Id, "DIR-PV", "Directrice d'agence", (PositionId?)null, PositionStatus.Active),
            (position.UnitId, position.Code, position.Title, position.ReportsToId, position.Status));
        var created = Assert.IsType<PositionCreated>(Assert.Single(Events(position)));
        Assert.Equal(
            new PositionCreated(position.Id, _branch.Reference(), "DIR-PV", "Directrice d'agence", null, _admin, _at) { FactId = created.FactId },
            created);
    }

    [Fact]
    public void Create_ReportingToAPositionOfAnyUnit_NamesItInTheFact()
    {
        var director = Created(_otherBranch, "DIR-CAP", "Directeur d'agence");

        var cashier = Created(_branch, "CAI-PV", "Caissier", reportsTo: director);

        Assert.Equal(director.Id, cashier.ReportsToId);
        Assert.Equal(director.Reference(), Assert.IsType<PositionCreated>(Assert.Single(Events(cashier))).ReportsTo);
    }

    [Fact]
    public void Create_InAnArchivedUnit_ReturnsUnitArchived()
    {
        var unit = Unit("OLD", "Ancienne agence");
        Assert.True(unit.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);

        Assert.Equal(OrganizationErrors.PositionUnitArchived, Position.Create(unit, "X", "X", null, codeTaken: false, _admin, _at).Error);
    }

    [Fact]
    public void Create_ReportingToAnArchivedPosition_ReturnsReportsToArchived()
    {
        var old = Archived(Created(_branch, "OLD", "Ancien poste"));

        Assert.Equal(OrganizationErrors.ReportsToArchived, Position.Create(_branch, "X", "X", old, codeTaken: false, _admin, _at).Error);
    }

    [Fact]
    public void Create_WithATakenCode_ReturnsCodeTaken()
    {
        Assert.Equal(OrganizationErrors.PositionCodeTaken, Position.Create(_branch, "DIR-PV", "X", null, codeTaken: true, _admin, _at).Error);
    }

    [Theory]
    [InlineData("", "Titre")]
    [InlineData("DIR PV", "Titre")]
    [InlineData("DIR-PV\n", "Titre")]
    [InlineData("DIR-PV", "  ")]
    [InlineData("DIR-PV", "Directrice\nd'agence")]
    public void Create_WithValuesAValidatorRefuses_Throws(string code, string title)
    {
        Assert.Throws<ArgumentException>(() => Position.Create(_branch, code, title, null, codeTaken: false, _admin, _at));
    }

    [Fact]
    public void Create_TakesATitleOfUpTo150Characters()
    {
        Assert.Equal(150, Created(_branch, "X", new string('t', 150)).Title.Length);
        Assert.Throws<ArgumentException>(() => Position.Create(_branch, "X", new string('t', 151), null, codeTaken: false, _admin, _at));
    }

    // Change

    [Fact]
    public void Change_SetsTheNewValues_AndRaisesThemBeforeAndAfter()
    {
        var director = Created(_otherBranch, "DIR-CAP", "Directeur d'agence");
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier"));

        var result = cashier.Change(_branch, _otherBranch, "CAI-CAP", " Caissière principale ", null, director, [director.Id], false, _admin, _at);

        Assert.True(result.IsSuccess);
        Assert.Equal((_otherBranch.Id, "CAI-CAP", "Caissière principale", (PositionId?)director.Id),
            (cashier.UnitId, cashier.Code, cashier.Title, cashier.ReportsToId));
        var changed = Assert.IsType<PositionChanged>(Assert.Single(Events(cashier)));
        Assert.Equal(new PositionDetails(_branch.Reference(), "CAI-PV", "Caissier", null), changed.Before);
        Assert.Equal(new PositionDetails(_otherBranch.Reference(), "CAI-CAP", "Caissière principale", director.Reference()), changed.After);
        Assert.Equal((cashier.Id, _admin, _at), (changed.PositionId, changed.ChangedBy, changed.OccurredAt));
    }

    [Fact]
    public void Change_MovingTheHeadToAnotherUnit_ClearsTheOldUnitsHead_AndRaisesItWithTheHeadAsItWas()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var unit = HeadedBy(_branch, director);

        Assert.True(director.Change(unit, _otherBranch, "DIR-CAP", "Directrice", null, null, [], false, _admin, _at).IsSuccess);

        Assert.Null(unit.HeadPositionId);
        var headChanged = Assert.IsType<OrgUnitHeadChanged>(Assert.Single(Events(unit)));
        Assert.Equal(
            new OrgUnitHeadChanged(unit.Id, "Agence de Pétion-Ville", new PositionReference(director.Id, "DIR-PV", "Directrice d'agence"), null, _admin, _at)
            {
                FactId = headChanged.FactId,
            },
            headChanged);
        Assert.IsType<PositionChanged>(Assert.Single(Events(director)));
    }

    [Fact]
    public void Change_OfTheHeadInItsUnit_KeepsItTheHead()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var unit = HeadedBy(_branch, director);

        Assert.True(director.Change(unit, unit, "DIR", "Directrice", null, null, [], false, _admin, _at).IsSuccess);

        Assert.Equal(director.Id, unit.HeadPositionId);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Change_RefusedForTheHead_KeepsItTheHead()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var unit = HeadedBy(_branch, director);

        Assert.Equal(OrganizationErrors.PositionCodeTaken, director.Change(unit, _otherBranch, "DIR-CAP", "Directrice", null, null, [], true, _admin, _at).Error);

        Assert.Equal(director.Id, unit.HeadPositionId);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Change_ToTheCurrentValuesOnceTrimmed_ChangesNothing_AndRaisesNothing()
    {
        var director = Created(_branch, "DIR-PV", "Directrice d'agence");
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier", reportsTo: director));

        var result = cashier.Change(_branch, _branch, "CAI-PV", " Caissier ", director, director, [], codeTaken: true, _admin, _at);

        Assert.True(result.IsSuccess);
        Assert.Empty(Events(cashier));
    }

    [Fact]
    public void Change_ToNoReportingLine_ClearsIt()
    {
        var director = Created(_branch, "DIR-PV", "Directrice d'agence");
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier", reportsTo: director));

        Assert.True(cashier.Change(_branch, _branch, "CAI-PV", "Caissier", director, null, [], false, _admin, _at).IsSuccess);

        Assert.Null(cashier.ReportsToId);
        Assert.Null(Assert.IsType<PositionChanged>(Assert.Single(Events(cashier))).After.ReportsTo);
    }

    [Fact]
    public void Change_ToReportToItself_ReturnsReportingCycle()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));

        var result = director.Change(_branch, _branch, "DIR-PV", "Directrice d'agence", null, director, [director.Id], false, _admin, _at);

        Assert.Equal(OrganizationErrors.ReportingCycle, result.Error);
        Assert.Null(director.ReportsToId);
        Assert.Empty(Events(director));
    }

    [Fact]
    public void Change_ToReportToAPositionBelowIt_ReturnsReportingCycle()
    {
        // cashier → supervisor → director: the director can't report to the cashier, whose chain comes back to the director.
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var supervisor = Created(_branch, "SUP-PV", "Superviseur", reportsTo: director);
        var cashier = Created(_branch, "CAI-PV", "Caissier", reportsTo: supervisor);

        var result = director.Change(
            _branch, _branch, "DIR-PV", "Directrice d'agence", null, cashier, [cashier.Id, supervisor.Id, director.Id], false, _admin, _at);

        Assert.Equal(OrganizationErrors.ReportingCycle, result.Error);
        Assert.Empty(Events(director));
    }

    [Fact]
    public void Change_ToReportToAnArchivedPosition_ReturnsReportsToArchived()
    {
        var old = Archived(Created(_branch, "OLD", "Ancien poste"));
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier"));

        Assert.Equal(
            OrganizationErrors.ReportsToArchived, cashier.Change(_branch, _branch, "CAI-PV", "Caissier", null, old, [old.Id], false, _admin, _at).Error);
    }

    [Fact]
    public void Change_ToAnArchivedUnit_ReturnsUnitArchived()
    {
        var old = Unit("OLD", "Ancienne agence");
        Assert.True(old.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier"));

        Assert.Equal(
            OrganizationErrors.PositionUnitArchived, cashier.Change(_branch, old, "CAI-PV", "Caissier", null, null, [], false, _admin, _at).Error);
        Assert.Equal(_branch.Id, cashier.UnitId);
    }

    [Fact]
    public void Change_ToATakenCode_ReturnsCodeTaken()
    {
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier"));

        Assert.Equal(
            OrganizationErrors.PositionCodeTaken, cashier.Change(_branch, _branch, "DIR-PV", "Caissier", null, null, [], true, _admin, _at).Error);
        Assert.Equal("CAI-PV", cashier.Code);
    }

    [Fact]
    public void Change_OfAnArchivedPosition_ReturnsPositionArchived()
    {
        var cashier = Fresh(Archived(Created(_branch, "CAI-PV", "Caissier")));

        Assert.Equal(
            OrganizationErrors.PositionArchived, cashier.Change(_branch, _branch, "CAI2", "Caissier", null, null, [], false, _admin, _at).Error);
    }

    [Fact]
    public void Change_GivenAnotherUnitOrReportingLineAsTheCurrentOne_Throws()
    {
        var director = Created(_branch, "DIR-PV", "Directrice d'agence");
        var cashier = Created(_branch, "CAI-PV", "Caissier", reportsTo: director);

        Assert.Throws<ArgumentException>(() => cashier.Change(_otherBranch, _branch, "CAI-PV", "Caissier", director, director, [], false, _admin, _at));
        Assert.Throws<ArgumentException>(() => cashier.Change(_branch, _branch, "CAI-PV", "Caissier", null, director, [], false, _admin, _at));
    }

    // Archive

    [Fact]
    public void Archive_ArchivesIt_AndRaisesItsUnitCodeAndTitle()
    {
        var cashier = Fresh(Created(_branch, "CAI-PV", "Caissier"));

        Assert.True(cashier.Archive(_branch, hasHolder: false, hasActiveReport: false, _admin, _at).IsSuccess);

        Assert.Equal(PositionStatus.Archived, cashier.Status);
        var archived = Assert.IsType<PositionArchived>(Assert.Single(Events(cashier)));
        Assert.Equal(new PositionArchived(cashier.Id, _branch.Reference(), "CAI-PV", "Caissier", _admin, _at) { FactId = archived.FactId }, archived);
    }

    [Fact]
    public void Archive_OfTheHead_ClearsItsUnitsHead_AndRaisesIt()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var unit = HeadedBy(_branch, director);

        Assert.True(director.Archive(unit, hasHolder: false, hasActiveReport: false, _admin, _at).IsSuccess);

        Assert.Null(unit.HeadPositionId);
        var headChanged = Assert.IsType<OrgUnitHeadChanged>(Assert.Single(Events(unit)));
        Assert.Equal((director.Reference(), (PositionReference?)null), (headChanged.Before, headChanged.After));
        Assert.IsType<PositionArchived>(Assert.Single(Events(director)));
    }

    [Fact]
    public void Archive_RefusedForTheHead_KeepsItTheHead()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var unit = HeadedBy(_branch, director);

        Assert.Equal(OrganizationErrors.PositionHasReports, director.Archive(unit, hasHolder: false, hasActiveReport: true, _admin, _at).Error);

        Assert.Equal(director.Id, unit.HeadPositionId);
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Archive_WhileAnActivePositionReportsToIt_ReturnsHasReports()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));

        Assert.Equal(OrganizationErrors.PositionHasReports, director.Archive(_branch, hasHolder: false, hasActiveReport: true, _admin, _at).Error);
        Assert.Equal(PositionStatus.Active, director.Status);
        Assert.Empty(Events(director));
    }

    [Fact]
    public void Archive_WhileAUserHoldsIt_NowOrLater_ReturnsHasHolders_BeforeItsReports()
    {
        var director = Fresh(Created(_branch, "DIR-PV", "Directrice d'agence"));
        var unit = HeadedBy(_branch, director);

        Assert.Equal(OrganizationErrors.PositionHasHolders, director.Archive(unit, hasHolder: true, hasActiveReport: true, _admin, _at).Error);
        Assert.Equal(PositionStatus.Active, director.Status);
        Assert.Equal(director.Id, unit.HeadPositionId);
        Assert.Empty(Events(director));
        Assert.Empty(Events(unit));
    }

    [Fact]
    public void Archive_OfAnArchivedPosition_ReturnsPositionArchived()
    {
        var cashier = Fresh(Archived(Created(_branch, "CAI-PV", "Caissier")));

        Assert.Equal(OrganizationErrors.PositionArchived, cashier.Archive(_branch, hasHolder: false, hasActiveReport: false, _admin, _at).Error);
    }

    [Fact]
    public void Archive_GivenAnotherUnit_Throws()
    {
        Assert.Throws<ArgumentException>(() => Created(_branch, "CAI-PV", "Caissier").Archive(_otherBranch, false, false, _admin, _at));
    }

    private OrgUnit Unit(string code, string name) => OrgUnit.Create(null, code, name, "Agence", codeTaken: false, _admin, _at).Value;

    private Position Created(OrgUnit unit, string code, string title, Position? reportsTo = null) =>
        Position.Create(unit, code, title, reportsTo, codeTaken: false, _admin, _at).Value;

    private Position Archived(Position position)
    {
        var unit = position.UnitId == _branch.Id ? _branch : _otherBranch;
        Assert.True(position.Archive(unit, hasHolder: false, hasActiveReport: false, _admin, _at).IsSuccess);
        return position;
    }

    // The unit with this position as its head, as loaded from the database: the event of setting it is already published.
    private OrgUnit HeadedBy(OrgUnit unit, Position head)
    {
        Assert.True(unit.SetHead(head, null, _admin, _at).IsSuccess);
        ((IHasIntegrationEvents)unit).ClearIntegrationEvents();
        return unit;
    }

    // As a position loaded from the database: its earlier events are already published.
    private static Position Fresh(Position position)
    {
        ((IHasIntegrationEvents)position).ClearIntegrationEvents();
        return position;
    }

    private static IReadOnlyList<IIntegrationEvent> Events(AggregateRoot aggregate) => ((IHasIntegrationEvents)aggregate).IntegrationEvents;
}
