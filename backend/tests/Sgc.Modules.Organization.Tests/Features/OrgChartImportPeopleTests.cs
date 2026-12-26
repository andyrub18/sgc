using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Organization.Domain;
using Sgc.Modules.Organization.Features.Import;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Features;

/// <summary>
/// What the people file's lines do (task B8): each gives a person a position under B4's rules, from a day in the browser's zone.
/// A dry run counts the people to invite; a commit needs every person to be a user, and starts the assignments with the facts of a hand-made one.
/// </summary>
public sealed class OrgChartImportPeopleTests
{
    // 15 December 2026, 14:00 in Port-au-Prince.
    private static readonly DateTimeOffset _now = new(2026, 12, 15, 19, 0, 0, TimeSpan.Zero);

    private readonly TimeZoneInfo _haiti = TimeZoneInfo.FindSystemTimeZoneById("America/Port-au-Prince");

    private readonly UserId _admin = UserId.New();

    // The tenant: its units, positions and assignments, and its users by address, whatever the case of its ASCII letters, as Identity answers.
    private readonly List<OrgUnit> _units = [];
    private readonly List<Position> _positions = [];
    private readonly List<Assignment> _assignments = [];
    private readonly Dictionary<string, IReadOnlyList<UserSummary>> _users = new(EmailAddress.Comparer);

    private readonly OrgUnit _agency;

    public OrgChartImportPeopleTests()
    {
        _agency = Unit("AG-PV");
        PositionIn("DIR-PV");
        PositionIn("CAI-PV");
        PositionIn("SC-PV");
    }

    // Done when

    [Fact]
    public void ThePeopleFileTwice_TheSecondImportChangesNothing()
    {
        User("rose@demo.test");
        User("paul@demo.test");
        PersonRow[] people = [new(2, "rose@demo.test", "DIR-PV", "", ""), new(3, "paul@demo.test", "CAI-PV", "acting", "2026-01-05"), new(4, "paul@demo.test", "SC-PV", "", "")];

        var first = Plan(people);
        Assert.Equal(new PeopleCounts(3, 0, 0), first.People);
        Assert.Equal(3, Apply(first).OfType<AssignmentStarted>().Count());

        var second = Plan(people);

        Assert.Empty(second.Errors);
        Assert.Equal(new PeopleCounts(0, 3, 0), second.People);
        Assert.Empty(Apply(second));
    }

    [Fact]
    public void ASecondPrimaryInTheFile_IsReportedWithItsLine()
    {
        User("rose@demo.test");

        var plan = Plan([new(2, "rose@demo.test", "DIR-PV", "primary", ""), new(3, "ROSE@demo.test", "CAI-PV", "principale", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 3, ImportColumns.Kind, OrganizationErrors.PrimaryExists.Code)], plan.Errors);
        Assert.Equal(new PeopleCounts(1, 0, 0), plan.People);
    }

    // Dry run and commit

    [Fact]
    public void ADryRun_CountsEachUnknownAddressOnce_AsSomeoneToInvite_AndTheirLinesAsAssignments()
    {
        User("rose@demo.test");

        var plan = Plan(
            [
                new(2, "nadege@demo.test", "DIR-PV", "", ""),
                new(3, "Nadege@Demo.test", "CAI-PV", "acting", ""),
                new(4, "wilson@demo.test", "SC-PV", "", ""),
                new(5, "rose@demo.test", "SC-PV", "", ""),
            ],
            dryRun: true);

        Assert.Empty(plan.Errors);
        Assert.Equal(new PeopleCounts(4, 0, 2), plan.People);
        Assert.Throws<InvalidOperationException>(() => plan.ApplyStructure(_admin, _now));
    }

    [Fact]
    public void AnAddress_IsOnePersonWhateverTheCaseOfItsAsciiLetters_AndItsDomainsOtherLettersAreComparedAsTheyAre()
    {
        var plan = Plan(
            [
                new(2, "emile@demo.test", "DIR-PV", "", ""),
                new(3, "EMILE@Demo.Test", "CAI-PV", "", ""),
                new(4, "elise@élan.test", "DIR-PV", "acting", ""),
                new(5, "elise@Élan.test", "SC-PV", "", ""),
            ],
            dryRun: true);

        // Emile is one person, given a second primary; the two addresses of elise are two people to invite, as Identity's query sees them (EmailAddress.Fold).
        Assert.Equal([new ImportError(ImportFile.People, 3, ImportColumns.Kind, OrganizationErrors.PrimaryExists.Code)], plan.Errors);
        Assert.Equal(new PeopleCounts(3, 0, 3), plan.People);
    }

    [Fact]
    public void ADryRun_ChecksTheFilesOwnRules_ForPeopleToInviteToo()
    {
        var plan = Plan(
            [new(2, "nadege@demo.test", "DIR-PV", "", ""), new(3, "nadege@demo.test", "CAI-PV", "", ""), new(4, "nadege@demo.test", "dir-pv", "acting", "")],
            dryRun: true);

        Assert.Equal(
            [
                new ImportError(ImportFile.People, 3, ImportColumns.Kind, OrganizationErrors.PrimaryExists.Code),
                new ImportError(ImportFile.People, 4, ImportColumns.PositionCode, OrganizationErrors.AlreadyHolder.Code),
            ],
            plan.Errors);
        Assert.Equal(new PeopleCounts(1, 0, 1), plan.People);
    }

    [Fact]
    public void ACommit_AnAddressNoUserHas_IsAnError_ThePeopleAreInvitedFirst()
    {
        var plan = Plan([new(2, "nadege@demo.test", "DIR-PV", "", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 2, ImportColumns.Email, OrganizationErrors.ImportUserNotFound)], plan.Errors);
        Assert.Equal(new PeopleCounts(0, 0, 0), plan.People);
    }

    [Fact]
    public void ACommit_StartsEachLinesAssignment_InAPositionOfThePositionsFileToo_WithTheFactsOfAHandMadeOne()
    {
        var rose = User("rose@demo.test", "Rose Célestin");
        var paul = User("paul@demo.test", "Paul Denis");

        var plan = Plan(
            [new(2, "rose@demo.test", "DIR-PV", "", "2026-03-02"), new(3, "PAUL@demo.test", "AGC-PV", "intérim", "")],
            positions: [new PositionRow(2, "AGC-PV", "Agent de crédit", "AG-PV", "DIR-PV", "")]);
        Assert.Empty(plan.Errors);
        var events = Apply(plan);

        var started = events.OfType<AssignmentStarted>().OrderBy(fact => fact.UserName, StringComparer.Ordinal).ToList();
        Assert.Equal(2, started.Count);
        Assert.Equal(
            (paul, "Paul Denis", "AGC-PV", AssignmentKind.Acting, _now, (DateTimeOffset?)null),
            (started[0].UserId, started[0].UserName, started[0].Position.Code, started[0].Kind, started[0].StartsAt, started[0].EndsAt));
        Assert.Equal(
            (rose, "Rose Célestin", "DIR-PV", AssignmentKind.Primary, new DateTimeOffset(2026, 3, 2, 5, 0, 0, TimeSpan.Zero)),
            (started[1].UserId, started[1].UserName, started[1].Position.Code, started[1].Kind, started[1].StartsAt));
        Assert.All(started, fact => Assert.Equal(("AG-PV", _admin, _now), (fact.Unit.Code, fact.StartedBy, fact.OccurredAt)));
    }

    [Fact]
    public void APeopleFileAlone_IsAnImport()
    {
        User("rose@demo.test");

        var plan = OrgChartImportPlan.Create(null, null, _units, _positions, People([new(2, "rose@demo.test", "DIR-PV", "", "")]));

        Assert.Null(plan.Units);
        Assert.Null(plan.Positions);
        Assert.Equal(new PeopleCounts(1, 0, 0), plan.People);
    }

    // B4's rules

    [Fact]
    public void ALineWhoseUserHoldsThePosition_ChangesNothing_WhateverItsKindAndStart_AFutureAssignmentIncluded()
    {
        var rose = User("rose@demo.test");
        var paul = User("paul@demo.test");
        Hold(rose, "DIR-PV", AssignmentKind.Acting, new DateTimeOffset(2025, 1, 6, 5, 0, 0, TimeSpan.Zero));
        Hold(paul, "CAI-PV", AssignmentKind.Primary, _now.AddMonths(1));

        var plan = Plan([new(2, "rose@demo.test", "DIR-PV", "primary", "2026-06-01"), new(3, "paul@demo.test", "CAI-PV", "acting", "")]);

        Assert.Empty(plan.Errors);
        Assert.Equal(new PeopleCounts(0, 2, 0), plan.People);
        Assert.Empty(Apply(plan));
    }

    [Fact]
    public void APrimaryWhileTheUserHasOneElsewhere_IsAnError_AnImportReplacesNone()
    {
        var rose = User("rose@demo.test");
        Hold(rose, "DIR-PV", AssignmentKind.Primary, _now.AddYears(-1));

        var plan = Plan([new(2, "rose@demo.test", "CAI-PV", "", ""), new(3, "rose@demo.test", "SC-PV", "acting", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 2, ImportColumns.Kind, OrganizationErrors.PrimaryExists.Code)], plan.Errors);
        Assert.Equal(new PeopleCounts(1, 0, 0), plan.People);
    }

    [Fact]
    public void APrimaryAfterTheOneElsewhereEnds_StartsIt()
    {
        var rose = User("rose@demo.test");
        Hold(rose, "DIR-PV", AssignmentKind.Primary, _now.AddYears(-1), endsAt: new DateTimeOffset(2027, 1, 4, 5, 0, 0, TimeSpan.Zero));

        var plan = Plan([new(2, "rose@demo.test", "CAI-PV", "", "2027-01-04")]);

        Assert.Empty(plan.Errors);
        Assert.Single(Apply(plan).OfType<AssignmentStarted>());
    }

    [Fact]
    public void AnEndedAssignmentOfThePosition_AfterTheLinesStart_MeansTheUserWouldHoldItTwice()
    {
        // Acting: a primary would meet the rule of one primary at a time first, as by hand.
        var rose = User("rose@demo.test");
        Hold(rose, "DIR-PV", AssignmentKind.Acting, new DateTimeOffset(2025, 1, 6, 5, 0, 0, TimeSpan.Zero), endsAt: new DateTimeOffset(2025, 6, 2, 4, 0, 0, TimeSpan.Zero));

        var overlapping = Plan([new(2, "rose@demo.test", "DIR-PV", "", "2025-03-03")]);
        var after = Plan([new(2, "rose@demo.test", "DIR-PV", "", "2025-06-02")]);

        Assert.Equal([new ImportError(ImportFile.People, 2, ImportColumns.PositionCode, OrganizationErrors.AlreadyHolder.Code)], overlapping.Errors);
        Assert.Empty(after.Errors);
        Assert.Equal(new PeopleCounts(1, 0, 0), after.People);
    }

    [Fact]
    public void ThePersonAndPositionTwice_IsReportedOnTheLaterLine_EvenWhenTheUserHoldsIt()
    {
        var rose = User("rose@demo.test");
        Hold(rose, "DIR-PV", AssignmentKind.Primary, _now.AddYears(-1));

        var plan = Plan([new(2, "rose@demo.test", "DIR-PV", "", ""), new(3, "Rose@demo.test", "dir-pv", "acting", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 3, ImportColumns.PositionCode, OrganizationErrors.AlreadyHolder.Code)], plan.Errors);
        Assert.Equal(new PeopleCounts(0, 1, 0), plan.People);
    }

    [Fact]
    public void ADeactivatedUser_IsAnError_UnlessTheyAlreadyHoldThePosition()
    {
        var rose = User("rose@demo.test", deactivated: true);
        Hold(rose, "DIR-PV", AssignmentKind.Primary, _now.AddYears(-1));

        var plan = Plan([new(2, "rose@demo.test", "DIR-PV", "", ""), new(3, "rose@demo.test", "CAI-PV", "acting", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 3, ImportColumns.Email, OrganizationErrors.AssignmentUserDeactivated.Code)], plan.Errors);
        Assert.Equal(new PeopleCounts(0, 1, 0), plan.People);
    }

    [Fact]
    public void AnAddressTwoUsersHave_IsAmbiguous()
    {
        _users["rose@demo.test"] = [new UserSummary(UserId.New(), "Rose Célestin", UserStatus.Active), new UserSummary(UserId.New(), "Jean Pierre", UserStatus.Active)];

        var plan = Plan([new(2, "rose@demo.test", "DIR-PV", "", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 2, ImportColumns.Email, OrganizationErrors.ImportUserAmbiguous)], plan.Errors);
    }

    // Cells

    [Theory]
    [InlineData("", AssignmentKind.Primary)]
    [InlineData("primary", AssignmentKind.Primary)]
    [InlineData("Principal", AssignmentKind.Primary)]
    [InlineData("PRINCIPALE", AssignmentKind.Primary)]
    [InlineData("prensipal", AssignmentKind.Primary)]
    [InlineData("acting", AssignmentKind.Acting)]
    [InlineData("Intérim", AssignmentKind.Acting)]
    [InlineData("INTÉRIM", AssignmentKind.Acting)]
    [InlineData("interim", AssignmentKind.Acting)]
    [InlineData("Enterim", AssignmentKind.Acting)]
    [InlineData(" acting ", AssignmentKind.Acting)]
    public void Kind_ReadsThreeLanguages_AndEmptyIsPrimary(string cell, AssignmentKind kind)
    {
        User("rose@demo.test");

        var started = Assert.Single(Apply(Plan([new(2, "rose@demo.test", "DIR-PV", cell, "")])).OfType<AssignmentStarted>());

        Assert.Equal(kind, started.Kind);
    }

    [Theory]
    [InlineData("2027-01-04", "2027-01-04T05:00:00Z")]
    [InlineData("2026-07-01", "2026-07-01T04:00:00Z")]
    [InlineData(" 2019-09-16 ", "2019-09-16T04:00:00Z")]
    public void StartDate_IsMidnightInTheBrowsersZone_AtThatDaysOwnOffset(string cell, string expected)
    {
        User("rose@demo.test");

        var started = Assert.Single(Apply(Plan([new(2, "rose@demo.test", "DIR-PV", "", cell)])).OfType<AssignmentStarted>());

        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), started.StartsAt);
    }

    [Theory]
    [InlineData("rose@demo.test", "DIR-PV", "", "", "", null)]
    [InlineData("", "DIR-PV", "", "", ImportColumns.Email, ValidationCodes.Required)]
    [InlineData("rose", "DIR-PV", "", "", ImportColumns.Email, ValidationCodes.Format)]
    [InlineData("Rose Célestin <rose@demo.test>", "DIR-PV", "", "", ImportColumns.Email, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "", "", "", ImportColumns.PositionCode, ValidationCodes.Required)]
    [InlineData("rose@demo.test", "DIR PV", "", "", ImportColumns.PositionCode, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "DIR-XX", "", "", ImportColumns.PositionCode, OrganizationErrors.ImportUnknownPosition)]
    [InlineData("rose@demo.test", "DIR-PV", "titulaire", "", ImportColumns.Kind, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "DIR-PV", "", "04/01/2027", ImportColumns.StartDate, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "DIR-PV", "", "2027-1-4", ImportColumns.StartDate, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "DIR-PV", "", "2027-02-30", ImportColumns.StartDate, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "DIR-PV", "", "2027-01-04T00:00", ImportColumns.StartDate, ValidationCodes.Format)]
    [InlineData("rose@demo.test", "DIR-PV", "", "0001-01-01", ImportColumns.StartDate, ValidationCodes.Range)]
    [InlineData("rose@demo.test", "DIR-PV", "", "9999-12-31", ImportColumns.StartDate, ValidationCodes.Range)]
    public void ACellThatBreaksItsRule_IsReportedInItsColumn(string email, string position, string kind, string startDate, string column, string? error)
    {
        User("rose@demo.test");

        var plan = Plan([new(2, email, position, kind, startDate)]);

        Assert.Equal(error is null ? [] : [new ImportError(ImportFile.People, 2, column, error)], plan.Errors);
    }

    [Fact]
    public void AnAddressLongerThanSmtpAllows_IsALengthError()
    {
        var plan = Plan([new(2, $"{new string('a', 320)}@demo.test", "DIR-PV", "", "")]);

        Assert.Equal([new ImportError(ImportFile.People, 2, ImportColumns.Email, ValidationCodes.Length)], plan.Errors);
    }

    [Fact]
    public void Errors_AreSortedByFileLineAndColumn_ThePeopleFileLast()
    {
        var plan = Plan(
            [new(3, "", "DIR-XX", "x", ""), new(2, "rose", "DIR-PV", "", "demain")],
            positions: [new PositionRow(2, "AGC-PV", "", "AG-PV", "", "")]);

        Assert.Equal(
            [
                new ImportError(ImportFile.Positions, 2, ImportColumns.Title, ValidationCodes.Required),
                new ImportError(ImportFile.People, 2, ImportColumns.Email, ValidationCodes.Format),
                new ImportError(ImportFile.People, 2, ImportColumns.StartDate, ValidationCodes.Format),
                new ImportError(ImportFile.People, 3, ImportColumns.Email, ValidationCodes.Required),
                new ImportError(ImportFile.People, 3, ImportColumns.PositionCode, OrganizationErrors.ImportUnknownPosition),
                new ImportError(ImportFile.People, 3, ImportColumns.Kind, ValidationCodes.Format),
            ],
            plan.Errors);
    }

    [Fact]
    public void Assignments_AreAppliedOnce_AfterTheHeads()
    {
        User("rose@demo.test");
        var plan = Plan([new(2, "rose@demo.test", "DIR-PV", "", "")]);

        plan.ApplyStructure(_admin, _now);
        Assert.Throws<InvalidOperationException>(() => plan.ApplyAssignments(_admin, _now));
        plan.ApplyHeads(_admin, _now);
        Assert.Single(plan.ApplyAssignments(_admin, _now));
        Assert.Throws<InvalidOperationException>(() => plan.ApplyAssignments(_admin, _now));
    }

    private OrgChartImportPlan Plan(IReadOnlyList<PersonRow> people, IReadOnlyList<PositionRow>? positions = null, bool dryRun = false) =>
        OrgChartImportPlan.Create(null, positions, _units, _positions, People(people, dryRun));

    private PeopleImport People(IReadOnlyList<PersonRow> rows, bool dryRun = false) => new(rows, _users, _assignments, _haiti, _now, dryRun);

    // Applies the plan as the import's endpoint does, keeps what it creates as the tenant's, and returns the facts the assignments raised,
    // which it then forgets, as a save would.
    private List<IIntegrationEvent> Apply(OrgChartImportPlan plan)
    {
        Assert.Empty(plan.Errors);
        var (units, positions) = plan.ApplyStructure(_admin, _now);
        _units.AddRange(units);
        _positions.AddRange(positions);
        plan.ApplyHeads(_admin, _now);
        var started = plan.ApplyAssignments(_admin, _now);
        _assignments.AddRange(started);

        var events = started.SelectMany(assignment => ((IHasIntegrationEvents)assignment).IntegrationEvents).ToList();
        Assert.All(events, @event => Assert.Equal(_admin, (@event as IAuditFact)?.Actor));
        AggregateRoot[] aggregates = [.. _units, .. _positions, .. _assignments];
        foreach (var aggregate in aggregates)
        {
            ((IHasIntegrationEvents)aggregate).ClearIntegrationEvents();
        }

        return events;
    }

    private UserId User(string email, string? name = null, bool deactivated = false)
    {
        var user = new UserSummary(UserId.New(), name ?? email, deactivated ? UserStatus.Deactivated : UserStatus.Active);
        _users[email] = [user];
        return user.Id;
    }

    private void Hold(UserId user, string positionCode, AssignmentKind kind, DateTimeOffset startsAt, DateTimeOffset? endsAt = null)
    {
        var position = _positions.Single(candidate => candidate.Code == positionCode);
        var unit = _units.Single(candidate => candidate.Id == position.UnitId);
        var assignment = Assignment.Start(position, unit, user, "Holder", false, kind, startsAt, endsAt, false, [], _admin, startsAt).Value;
        ((IHasIntegrationEvents)assignment).ClearIntegrationEvents();
        _assignments.Add(assignment);
    }

    private OrgUnit Unit(string code)
    {
        var unit = OrgUnit.Create(null, code, code, "Agence", codeTaken: false, _admin, _now).Value;
        ((IHasIntegrationEvents)unit).ClearIntegrationEvents();
        _units.Add(unit);
        return unit;
    }

    private void PositionIn(string code)
    {
        var position = Position.Create(_agency, code, code, null, codeTaken: false, _admin, _now).Value;
        ((IHasIntegrationEvents)position).ClearIntegrationEvents();
        _positions.Add(position);
    }
}
