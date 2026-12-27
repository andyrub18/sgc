using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Features.Import;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Features;

/// <summary>
/// What an import's rows do to a tenant's org chart (task B7): the errors it reports with their line and column, the counts,
/// and the changes and facts of a commit, which are those of the same changes made by hand.
/// </summary>
public sealed class OrgChartImportPlanTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly UserId _admin = UserId.New();

    // The tenant's org chart, as loaded from the database: every unit and position, archived ones included.
    private readonly List<OrgUnit> _units = [];
    private readonly List<Position> _positions = [];

    // Done when

    [Fact]
    public void TheSameFilesTwice_TheSecondImportChangesNothing_AndRaisesNothing()
    {
        Unit("DG", name: "Direction");
        UnitRow[] units =
        [
            new(2, "AG-PV", "Agence de Pétion-Ville", "Agence", "RES"),
            new(3, "dg", " Direction générale ", "Direction", ""),
            new(4, "RES", "Réseau", "Direction", "DG"),
        ];
        PositionRow[] positions =
        [
            new(2, "CAI-PV", "Caissier", "AG-PV", "DIR-PV", ""),
            new(3, "DIR-PV", "Directrice d'agence", "AG-PV", "DIR-RES", "oui"),
            new(4, "DIR-RES", "Directeur du réseau", "RES", "", "x"),
        ];

        var first = Plan(units, positions);
        Assert.Equal(new ImportCounts(2, 1, 0), first.Units);
        Assert.Equal(new ImportCounts(3, 0, 0), first.Positions);
        Assert.NotEmpty(Apply(first));

        var second = Plan(units, positions);

        Assert.Empty(second.Errors);
        Assert.Equal(new ImportCounts(0, 0, 3), second.Units);
        Assert.Equal(new ImportCounts(0, 0, 3), second.Positions);
        Assert.Empty(Apply(second));
    }

    // Units

    [Fact]
    public void NewCodes_CreateUnits_AChildBeforeItsParentIncluded()
    {
        var plan = Plan(
        [
            new(2, "PAIE", "Paie", "Service", "RH"),
            new(3, "RH", "Ressources humaines", "Direction", ""),
        ]);

        Assert.Empty(plan.Errors);
        Assert.Equal(new ImportCounts(2, 0, 0), plan.Units);
        Assert.Null(plan.Positions);
        var events = Apply(plan);

        var (hr, payroll) = (UnitCoded("RH"), UnitCoded("PAIE"));
        Assert.Equal(OrgUnitPath.Root(hr.Id), hr.Path);
        Assert.Equal(hr.Id, payroll.ParentId);
        Assert.Equal(hr.Path.Child(payroll.Id), payroll.Path);
        Assert.Equal(2, events.OfType<OrgUnitCreated>().Count());
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void AnActiveUnitsCode_WhateverTheCase_UpdatesIt_AndRaisesTheChange()
    {
        var hr = Unit("RH", name: "Ressources humaines");

        var plan = Plan([new(2, "rh", "Capital humain", "Direction", "")]);

        Assert.Equal(new ImportCounts(0, 1, 0), plan.Units);
        var changed = Assert.IsType<OrgUnitChanged>(Assert.Single(Apply(plan)));
        Assert.Equal(("rh", "Capital humain"), (changed.After.Code, changed.After.Name));
        Assert.Equal(("rh", "Capital humain"), (hr.Code, hr.Name));
    }

    [Fact]
    public void ARowWithTheStoredValues_SpacesAroundThem_IsUnchanged_AndRaisesNothing()
    {
        Unit("RH", name: "Ressources humaines");

        var plan = Plan([new(2, " RH ", "  Ressources humaines ", " Direction", " ")]);

        Assert.Empty(plan.Errors);
        Assert.Equal(new ImportCounts(0, 0, 1), plan.Units);
        Assert.Empty(Apply(plan));
    }

    [Fact]
    public void AnotherParent_MovesTheUnit_AndItsSubUnitsFollowWithoutAFactOfTheirOwn()
    {
        var hr = Unit("RH");
        var payroll = Unit("PAIE", parent: hr);
        var pay = Unit("SALAIRES", parent: payroll);
        var finance = Unit("FIN");

        var plan = Plan([new(2, "PAIE", "PAIE", "Direction", "FIN")]);

        Assert.Equal(new ImportCounts(0, 1, 0), plan.Units);
        var moved = Assert.IsType<OrgUnitMoved>(Assert.Single(Apply(plan)));
        Assert.Equal((hr.Id, finance.Id), (moved.Before!.Id, moved.After!.Id));
        Assert.Equal(finance.Path.Child(payroll.Id), payroll.Path);
        Assert.Equal(payroll.Path.Child(pay.Id), pay.Path);
    }

    [Fact]
    public void AnEmptyParent_MovesTheUnitToTheTop()
    {
        var hr = Unit("RH");
        var payroll = Unit("PAIE", parent: hr);

        var plan = Plan([new(2, "PAIE", "PAIE", "Direction", "")]);

        Assert.Equal(new ImportCounts(0, 1, 0), plan.Units);
        Assert.IsType<OrgUnitMoved>(Assert.Single(Apply(plan)));
        Assert.Null(payroll.ParentId);
        Assert.Equal(OrgUnitPath.Root(payroll.Id), payroll.Path);
    }

    [Fact]
    public void AnArchivedUnitsCode_CreatesANewUnit()
    {
        var archived = Unit("RH");
        Assert.True(archived.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);
        Fresh(archived);

        var plan = Plan([new(2, "RH", "Ressources humaines", "Direction", "")]);

        Assert.Equal(new ImportCounts(1, 0, 0), plan.Units);
        Assert.IsType<OrgUnitCreated>(Assert.Single(Apply(plan)));
        Assert.Equal(2, _units.Count(unit => unit.Code == "RH"));
    }

    [Fact]
    public void ArchivedUnitsUnderAMovedOne_FollowItToo()
    {
        var hr = Unit("RH");
        var old = Unit("OLD", parent: hr);
        Assert.True(old.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);
        Fresh(old);
        var finance = Unit("FIN");

        Apply(Plan([new(2, "RH", "RH", "Direction", "FIN")]));

        Assert.Equal(finance.Path.Child(hr.Id).Child(old.Id), old.Path);
    }

    [Fact]
    public void AParentNoRowOrActiveUnitHas_IsAnUnknownUnit_OnItsLine()
    {
        var archived = Unit("OLD");
        Assert.True(archived.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);

        var plan = Plan(
        [
            new(2, "RH", "Ressources humaines", "Direction", "DG"),
            new(3, "FIN", "Finances", "Direction", "OLD"),
        ]);

        Assert.Equal(
            [
                new ImportError(ImportFile.Units, 2, ImportColumns.ParentCode, OrganizationErrors.ImportUnknownUnit),
                new ImportError(ImportFile.Units, 3, ImportColumns.ParentCode, OrganizationErrors.ImportUnknownUnit),
            ],
            plan.Errors);
        Assert.Equal(new ImportCounts(0, 0, 0), plan.Units);
    }

    [Fact]
    public void ACodeTwiceInAFile_WhateverTheCase_IsReportedOnTheLaterRow()
    {
        var plan = Plan(
        [
            new(2, "RH", "Ressources humaines", "Direction", ""),
            new(3, "rh", "Capital humain", "Direction", ""),
            new(4, "PAIE", "Paie", "Service", "rh"),
        ]);

        Assert.Equal([new ImportError(ImportFile.Units, 3, ImportColumns.Code, OrganizationErrors.ImportDuplicateCode)], plan.Errors);
        Assert.Equal(new ImportCounts(2, 0, 0), plan.Units);
    }

    [Fact]
    public void ALoopOfParents_IsReportedOnEachOfItsRows()
    {
        var plan = Plan(
        [
            new(2, "A", "A", "T", "C"),
            new(3, "B", "B", "T", "A"),
            new(4, "C", "C", "T", "B"),
            new(5, "D", "D", "T", "A"),
            new(6, "E", "E", "T", "E"),
        ]);

        Assert.Equal(
            [
                new ImportError(ImportFile.Units, 2, ImportColumns.ParentCode, OrganizationErrors.ImportParentCycle),
                new ImportError(ImportFile.Units, 3, ImportColumns.ParentCode, OrganizationErrors.ImportParentCycle),
                new ImportError(ImportFile.Units, 4, ImportColumns.ParentCode, OrganizationErrors.ImportParentCycle),
                new ImportError(ImportFile.Units, 6, ImportColumns.ParentCode, OrganizationErrors.ImportParentCycle),
            ],
            plan.Errors);
        Assert.Equal(new ImportCounts(1, 0, 0), plan.Units);
    }

    [Fact]
    public void AMoveUnderOwnSubUnit_IsALoopThroughTheTenantsTree()
    {
        var hr = Unit("RH");
        Unit("PAIE", parent: hr);

        var plan = Plan([new(2, "RH", "RH", "Direction", "PAIE")]);

        Assert.Equal([new ImportError(ImportFile.Units, 2, ImportColumns.ParentCode, OrganizationErrors.ImportParentCycle)], plan.Errors);
    }

    [Fact]
    public void RowsPastTheLastLevel_AreEachReported_AndAChainOfTwentyIsApplied()
    {
        var tooDeep = Plan(Chain(22));

        Assert.Equal(
            [
                new ImportError(ImportFile.Units, 22, ImportColumns.ParentCode, OrganizationErrors.TooDeep.Code),
                new ImportError(ImportFile.Units, 23, ImportColumns.ParentCode, OrganizationErrors.TooDeep.Code),
            ],
            tooDeep.Errors);
        Assert.Equal(new ImportCounts(20, 0, 0), tooDeep.Units);

        Apply(Plan(Chain(20)));
        Assert.Equal(20, UnitCoded("U19").Path.Depth);
    }

    [Fact]
    public void AMoveThatTakesSubUnitsTheFileLeavesOutPastTheLastLevel_IsReportedOnce_OnItsRow()
    {
        var low = Below(null, "N", 18)[^1];
        var hr = Unit("RH");
        Below(hr, "RH", 4);

        // RH fits on the 19th level. Its sub-units go down to the 23rd.
        var plan = Plan([new(2, "RH", "RH", "Direction", low.Code)]);

        Assert.Equal([new ImportError(ImportFile.Units, 2, ImportColumns.ParentCode, OrganizationErrors.TooDeep.Code)], plan.Errors);
    }

    [Fact]
    public void AnArchivedSubUnitPastTheLastLevel_CountsToo()
    {
        var low = Below(null, "N", 19)[^1];
        var hr = Unit("RH");
        var old = Unit("OLD", parent: hr);
        Assert.True(old.Archive(hasActiveSubUnit: false, hasActivePosition: false, _admin, _at).IsSuccess);
        Fresh(old);

        var plan = Plan([new(2, "RH", "RH", "Direction", low.Code)]);

        Assert.Equal([new ImportError(ImportFile.Units, 2, ImportColumns.ParentCode, OrganizationErrors.TooDeep.Code)], plan.Errors);
    }

    [Fact]
    public void AUnitPastTheLastLevel_WithoutARow_IsReportedOnTheClosestRowAboveIt()
    {
        var low = Below(null, "N", 18)[^1];
        var hr = Unit("RH");
        var payroll = Unit("PAIE", parent: hr);
        Unit("PAIE-1", parent: payroll);

        // RH on the 19th level and PAIE on the 20th fit: only PAIE-1 doesn't, and PAIE's row is the closest.
        var plan = Plan([new(2, "RH", "RH", "Direction", low.Code), new(3, "PAIE", "PAIE", "Direction", "RH")]);

        Assert.Equal([new ImportError(ImportFile.Units, 3, ImportColumns.ParentCode, OrganizationErrors.TooDeep.Code)], plan.Errors);
    }

    [Fact]
    public void SubUnitsThatAnotherRowTakesAway_DontCount()
    {
        var low = Below(null, "N", 19)[^1];
        var hr = Unit("RH");
        var payroll = Unit("PAIE", parent: hr);

        // RH goes to the 20th level, once PAIE has left it for the top.
        Apply(Plan([new(2, "RH", "RH", "Direction", low.Code), new(3, "PAIE", "PAIE", "Direction", "")]));

        Assert.Equal((20, 1), (hr.Path.Depth, payroll.Path.Depth));
    }

    [Fact]
    public void AUnitUnderALoop_HasNoLevel_SoOnlyTheLoopIsReported()
    {
        var plan = Plan([new(2, "A", "A", "T", "B"), new(3, "B", "B", "T", "A"), new(4, "C", "C", "T", "A")]);

        Assert.Equal([2, 3], plan.Errors.Select(error => error.Line));
        Assert.All(plan.Errors, error => Assert.Equal(OrganizationErrors.ImportParentCycle, error.Code));
    }

    [Fact]
    public void AMoveThatAnotherRowUndoes_IsNoLoop()
    {
        var hr = Unit("RH");
        var payroll = Unit("PAIE", parent: hr);

        // PAIE leaves RH for the top, and RH goes under PAIE: the two rows swap them.
        var plan = Plan(
        [
            new(2, "RH", "RH", "Direction", "PAIE"),
            new(3, "PAIE", "PAIE", "Direction", ""),
        ]);

        Assert.Empty(plan.Errors);
        Apply(plan);
        Assert.Equal(OrgUnitPath.Root(payroll.Id), payroll.Path);
        Assert.Equal(payroll.Path.Child(hr.Id), hr.Path);
    }

    [Theory]
    [InlineData("", "Nom", "Type", "", ImportColumns.Code, "validation.required")]
    [InlineData("A23456789012345678901234567890123", "Nom", "Type", "", ImportColumns.Code, "validation.length")]
    [InlineData("D G", "Nom", "Type", "", ImportColumns.Code, "validation.format")]
    [InlineData("DÉ", "Nom", "Type", "", ImportColumns.Code, "validation.format")]
    [InlineData("DG", " ", "Type", "", ImportColumns.Name, "validation.required")]
    [InlineData("DG", "Ligne\nautre", "Type", "", ImportColumns.Name, "validation.format")]
    [InlineData("DG", "Nom", "", "", ImportColumns.Type, "validation.required")]
    [InlineData("DG", "Nom", "Type", "D.G", ImportColumns.ParentCode, "validation.format")]
    public void ACellThatBreaksItsRule_IsReportedInItsColumn(string code, string name, string type, string parent, string column, string error)
    {
        var plan = Plan([new(7, code, name, type, parent)]);

        Assert.Equal([new ImportError(ImportFile.Units, 7, column, error)], plan.Errors);
    }

    [Fact]
    public void TextsLongerThanTheirLimit_AreReportedWithTheLengthCode()
    {
        var plan = Plan([new(2, "DG", new string('n', OrgUnit.NameMaxLength + 1), new string('t', OrgUnit.TypeMaxLength + 1), "")]);

        Assert.Equal(
            [
                new ImportError(ImportFile.Units, 2, ImportColumns.Name, "validation.length"),
                new ImportError(ImportFile.Units, 2, ImportColumns.Type, "validation.length"),
            ],
            plan.Errors);
    }

    [Fact]
    public void RowsNamingARowWithAnError_GetNoErrorOfTheirOwn()
    {
        var plan = Plan(
            [new(2, "RH", "", "Direction", ""), new(3, "PAIE", "Paie", "Service", "RH")],
            [new(2, "DRH", "Directeur", "RH", "", "oui")]);

        Assert.Equal([new ImportError(ImportFile.Units, 2, ImportColumns.Name, "validation.required")], plan.Errors);
        Assert.Equal(new ImportCounts(1, 0, 0), plan.Units);
        Assert.Equal(new ImportCounts(1, 0, 0), plan.Positions);
    }

    // Positions

    [Fact]
    public void NewPositions_AreCreatedInTheirUnits_AReportBeforeItsManagerIncluded()
    {
        var branch = Unit("AG-PV");

        var plan = Plan(
            null,
            [
                new(2, "CAI-PV", "Caissier", "AG-PV", "DIR-PV", ""),
                new(3, "DIR-PV", "Directrice d'agence", "ag-pv", "", "non"),
            ]);

        Assert.Empty(plan.Errors);
        Assert.Null(plan.Units);
        Assert.Equal(new ImportCounts(2, 0, 0), plan.Positions);
        var events = Apply(plan);

        var (cashier, director) = (PositionCoded("CAI-PV"), PositionCoded("DIR-PV"));
        Assert.Equal((branch.Id, branch.Id), (cashier.UnitId, director.UnitId));
        Assert.Equal(director.Id, cashier.ReportsToId);
        Assert.Null(branch.HeadPositionId);
        Assert.Equal(2, events.OfType<PositionCreated>().Count());
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void AnActivePositionsCode_UpdatesIt_AndAnEmptyReportsToClearsTheLine()
    {
        var branch = Unit("AG-PV");
        var director = PositionIn("DIR-PV", branch);
        var cashier = PositionIn("CAI-PV", branch, reportsTo: director);

        var plan = Plan(null, [new(2, "cai-pv", "Caissière", "AG-PV", "", "")]);

        Assert.Equal(new ImportCounts(0, 1, 0), plan.Positions);
        var changed = Assert.IsType<PositionChanged>(Assert.Single(Apply(plan)));
        Assert.Null(changed.After.ReportsTo);
        Assert.Equal(("cai-pv", "Caissière", (PositionId?)null), (cashier.Code, cashier.Title, cashier.ReportsToId));
    }

    [Fact]
    public void APositionMovedToANewUnit_GoesThere()
    {
        var branch = Unit("AG-PV");
        var cashier = PositionIn("CAI", branch);

        var plan = Plan([new(2, "AG-CAP", "Agence du Cap", "Agence", "")], [new(2, "CAI", "CAI", "AG-CAP", "", "")]);

        Assert.Equal(new ImportCounts(1, 0, 0), plan.Units);
        Assert.Equal(new ImportCounts(0, 1, 0), plan.Positions);
        Apply(plan);
        Assert.Equal(UnitCoded("AG-CAP").Id, cashier.UnitId);
    }

    [Fact]
    public void UnknownUnitsAndPositions_AreReportedOnTheirLine()
    {
        Unit("AG-PV");
        var archived = PositionIn("OLD", _units[0]);
        Assert.True(archived.Archive(_units[0], hasHolder: false, hasActiveReport: false, _admin, _at).IsSuccess);

        var plan = Plan(
            null,
            [
                new(2, "CAI-PV", "Caissier", "AG-CAP", "", ""),
                new(3, "DIR-PV", "Directrice", "AG-PV", "OLD", ""),
            ]);

        Assert.Equal(
            [
                new ImportError(ImportFile.Positions, 2, ImportColumns.UnitCode, OrganizationErrors.ImportUnknownUnit),
                new ImportError(ImportFile.Positions, 3, ImportColumns.ReportsToCode, OrganizationErrors.ImportUnknownPosition),
            ],
            plan.Errors);
    }

    [Fact]
    public void ALoopOfReportingLines_IsReportedOnEachOfItsRows_ThroughTheTenantsLinesToo()
    {
        var branch = Unit("AG");
        var director = PositionIn("DIR", branch);
        PositionIn("ADJ", branch, reportsTo: director);

        var plan = Plan(null, [new(2, "DIR", "DIR", "AG", "ADJ", "")]);

        Assert.Equal([new ImportError(ImportFile.Positions, 2, ImportColumns.ReportsToCode, OrganizationErrors.ImportReportingCycle)], plan.Errors);
    }

    [Fact]
    public void APositionCodeTwice_IsReportedOnTheLaterRow()
    {
        Unit("AG");

        var plan = Plan(null, [new(2, "CAI", "Caissier", "AG", "", ""), new(5, "Cai", "Caissière", "AG", "", "")]);

        Assert.Equal([new ImportError(ImportFile.Positions, 5, ImportColumns.Code, OrganizationErrors.ImportDuplicateCode)], plan.Errors);
    }

    [Fact]
    public void TwoHeadsForOneUnit_TheLaterRowIsReported()
    {
        Unit("AG");

        var plan = Plan(null, [new(2, "DIR", "Directrice", "AG", "", "oui"), new(3, "ADJ", "Adjoint", "ag", "", "1")]);

        Assert.Equal([new ImportError(ImportFile.Positions, 3, ImportColumns.UnitHead, OrganizationErrors.ImportTwoHeads)], plan.Errors);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("TRUE", true)]
    [InlineData("Yes", true)]
    [InlineData("oui", true)]
    [InlineData("Wi", true)]
    [InlineData("x", true)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("NO", false)]
    [InlineData("Non", false)]
    public void UnitHead_ReadsYesAndNoInThreeLanguages(string cell, bool head)
    {
        var branch = Unit("AG");

        Apply(Plan(null, [new(2, "DIR", "Directrice", "AG", "", $" {cell} ")]));

        Assert.Equal(head, branch.HeadPositionId == PositionCoded("DIR").Id);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("o")]
    [InlineData("2")]
    public void UnitHead_AnyOtherValue_IsAFormatError(string cell)
    {
        Unit("AG");

        var plan = Plan(null, [new(2, "DIR", "Directrice", "AG", "", cell)]);

        Assert.Equal([new ImportError(ImportFile.Positions, 2, ImportColumns.UnitHead, "validation.format")], plan.Errors);
    }

    [Fact]
    public void AHeadsRowThatSaysNo_ClearsTheHead()
    {
        var branch = Unit("AG");
        var director = Head(branch, PositionIn("DIR", branch));

        var plan = Plan(null, [new(2, "DIR", "DIR", "AG", "", "")]);

        Assert.Equal(new ImportCounts(0, 1, 0), plan.Positions);
        var changed = Assert.IsType<OrgUnitHeadChanged>(Assert.Single(Apply(plan)));
        Assert.Equal((director.Id, (PositionId?)null), (changed.Before!.Id, changed.After?.Id));
        Assert.Null(branch.HeadPositionId);
    }

    [Fact]
    public void ANewHead_ReplacesTheUnitsHead_InOneFact()
    {
        var branch = Unit("AG");
        var director = Head(branch, PositionIn("DIR", branch));
        var deputy = PositionIn("ADJ", branch);

        var plan = Plan(null, [new(2, "DIR", "DIR", "AG", "", "non"), new(3, "ADJ", "ADJ", "AG", "", "oui")]);

        Assert.Equal(new ImportCounts(0, 1, 1), plan.Positions);
        var changed = Assert.IsType<OrgUnitHeadChanged>(Assert.Single(Apply(plan)));
        Assert.Equal((director.Id, deputy.Id), (changed.Before!.Id, changed.After!.Id));
        Assert.Equal(deputy.Id, branch.HeadPositionId);
    }

    [Fact]
    public void AHeadMovedToAnotherUnit_StopsBeingTheOldUnitsHead_AndMayHeadTheNewOne()
    {
        var branch = Unit("AG");
        var other = Unit("AG2");
        var director = Head(branch, PositionIn("DIR", branch));

        var events = Apply(Plan(null, [new(2, "DIR", "DIR", "AG2", "", "oui")]));

        Assert.Null(branch.HeadPositionId);
        Assert.Equal(director.Id, other.HeadPositionId);
        Assert.Equal(2, events.OfType<OrgUnitHeadChanged>().Count());
        Assert.Single(events.OfType<PositionChanged>());
    }

    [Fact]
    public void ANewUnitsHead_CanBeANewPosition()
    {
        var plan = Plan([new(2, "AG", "Agence", "Agence", "")], [new(2, "DIR", "Directrice", "AG", "", "oui")]);

        var events = Apply(plan);

        Assert.Equal(PositionCoded("DIR").Id, UnitCoded("AG").HeadPositionId);
        Assert.Single(events.OfType<OrgUnitHeadChanged>());
    }

    [Fact]
    public void AUnitsFileAlone_LeavesPositionsAndHeadsAsTheyAre()
    {
        var branch = Unit("AG");
        var director = Head(branch, PositionIn("DIR", branch));

        var plan = Plan([new(2, "AG", "Agence", "Agence", "")]);

        Assert.Null(plan.Positions);
        Apply(plan);
        Assert.Equal(director.Id, branch.HeadPositionId);
    }

    // The report

    [Fact]
    public void Errors_AreSortedByFileLineAndColumn()
    {
        var plan = Plan(
            [new(3, "B", "", "T", "X"), new(2, "A", "A", "", "")],
            [new(2, "P", "", "Z", "", "peut-être")]);

        Assert.Equal(
            [
                new ImportError(ImportFile.Units, 2, ImportColumns.Type, "validation.required"),
                new ImportError(ImportFile.Units, 3, ImportColumns.Name, "validation.required"),
                new ImportError(ImportFile.Units, 3, ImportColumns.ParentCode, OrganizationErrors.ImportUnknownUnit),
                new ImportError(ImportFile.Positions, 2, ImportColumns.Title, "validation.required"),
                new ImportError(ImportFile.Positions, 2, ImportColumns.UnitCode, OrganizationErrors.ImportUnknownUnit),
                new ImportError(ImportFile.Positions, 2, ImportColumns.UnitHead, "validation.format"),
            ],
            plan.Errors);
    }

    [Fact]
    public void APlanWithErrors_AppliesNothing()
    {
        var plan = Plan([new(2, "A", "", "T", "")]);

        Assert.Throws<InvalidOperationException>(() => plan.ApplyStructure(_admin, _at));
    }

    [Fact]
    public void Heads_AreAppliedOnce_AfterTheStructure()
    {
        Unit("AG");
        var plan = Plan(null, [new(2, "DIR", "Directrice", "AG", "", "oui")]);

        Assert.Throws<InvalidOperationException>(() => plan.ApplyHeads(_admin, _at));
        plan.ApplyStructure(_admin, _at);
        Assert.Throws<InvalidOperationException>(() => plan.ApplyStructure(_admin, _at));
        plan.ApplyHeads(_admin, _at);
        Assert.Throws<InvalidOperationException>(() => plan.ApplyHeads(_admin, _at));
    }

    [Fact]
    public void AnImportWithoutFiles_IsABug()
    {
        Assert.Throws<ArgumentException>(() => OrgChartImportPlan.Create(null, null, _units, _positions));
    }

    [Fact]
    public void ChainsThousandsOfRowsDeep_ArePlannedAndAppliedWithoutOverflowingTheStack()
    {
        // A loop through 5,000 rows, the most a file has: each of its rows gets the error.
        var loop = Chain(5_000);
        loop[0] = loop[0] with { ParentCode = "U4999" };
        var looping = Plan(loop);

        Assert.Equal(5_000, looping.Errors.Count);
        Assert.All(looping.Errors, error => Assert.Equal(OrganizationErrors.ImportParentCycle, error.Code));

        // Without the loop, all but the first levels are past the last one.
        var chain = Plan(Chain(5_000));
        Assert.Equal(5_000 - OrgUnit.MaxDepth, chain.Errors.Count);
        Assert.All(chain.Errors, error => Assert.Equal(OrganizationErrors.TooDeep.Code, error.Code));

        // Reporting lines have no last level: a chain of them is applied, managers first.
        Apply(Plan(
            Chain(1),
            [.. Enumerable.Range(0, 1_000).Select(i => new PositionRow(i + 2, $"P{i}", $"P{i}", "U0", i == 0 ? "" : $"P{i - 1}", ""))]));
        Assert.Equal(PositionCoded("P998").Id, PositionCoded("P999").ReportsToId);
    }

    // A units file whose rows are each under the one before: U0 on line 2, at the top.
    private static List<UnitRow> Chain(int length) =>
        [.. Enumerable.Range(0, length).Select(i => new UnitRow(i + 2, $"U{i}", $"U{i}", "T", i == 0 ? "" : $"U{i - 1}"))];

    // The tenant's own units, each under the one before, from <code>-1 under top.
    private List<OrgUnit> Below(OrgUnit? top, string code, int levels)
    {
        var units = new List<OrgUnit>();
        for (var level = 1; level <= levels; level++)
        {
            units.Add(Unit($"{code}-{level}", units.LastOrDefault() ?? top));
        }

        return units;
    }

    private OrgChartImportPlan Plan(IReadOnlyList<UnitRow>? units, IReadOnlyList<PositionRow>? positions = null) =>
        OrgChartImportPlan.Create(units, positions, _units, _positions);

    // Applies the plan as the import's endpoint does, keeps what it creates as the tenant's, and returns the facts it raised, which it then forgets,
    // as a save would.
    private List<IIntegrationEvent> Apply(OrgChartImportPlan plan)
    {
        Assert.Empty(plan.Errors);
        var (units, positions) = plan.ApplyStructure(_admin, _at);
        _units.AddRange(units);
        _positions.AddRange(positions);
        plan.ApplyHeads(_admin, _at);

        AggregateRoot[] aggregates = [.. _units, .. _positions];
        var events = aggregates.SelectMany(aggregate => ((IHasIntegrationEvents)aggregate).IntegrationEvents).ToList();
        Assert.All(events, @event => Assert.Equal(_admin, ActorOf(@event)));
        foreach (var aggregate in aggregates)
        {
            Fresh(aggregate);
        }

        return events;
    }

    private static UserId? ActorOf(IIntegrationEvent @event) => (@event as IAuditFact)?.Actor;

    private OrgUnit Unit(string code, OrgUnit? parent = null, string? name = null)
    {
        var unit = OrgUnit.Create(parent, code, name ?? code, "Direction", codeTaken: false, _admin, _at).Value;
        _units.Add(Fresh(unit));
        return unit;
    }

    private Position PositionIn(string code, OrgUnit unit, Position? reportsTo = null)
    {
        var position = Position.Create(unit, code, code, reportsTo, codeTaken: false, _admin, _at).Value;
        _positions.Add(Fresh(position));
        return position;
    }

    private Position Head(OrgUnit unit, Position head)
    {
        Assert.True(unit.SetHead(head, null, _admin, _at).IsSuccess);
        Fresh(unit);
        return head;
    }

    private OrgUnit UnitCoded(string code) => _units.Single(unit => unit.Code == code && unit.Status == OrgUnitStatus.Active);

    private Position PositionCoded(string code) => _positions.Single(position => position.Code == code && position.Status == PositionStatus.Active);

    // As loaded from the database: its earlier events are already published.
    private static T Fresh<T>(T aggregate)
        where T : AggregateRoot
    {
        ((IHasIntegrationEvents)aggregate).ClearIntegrationEvents();
        return aggregate;
    }
}
