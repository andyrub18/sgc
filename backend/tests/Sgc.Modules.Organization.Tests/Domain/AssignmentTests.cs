using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Tests.Domain;

/// <summary>
/// The rules of an assignment (task B4): one primary assignment at a time, replaced on request; a position held once at a time;
/// dates in the past or the future, the end after the start; ending only brings the end closer, and withdraws one that hasn't started.
/// </summary>
public sealed class AssignmentTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    private readonly UserId _admin = UserId.New();

    private readonly UserId _marie = UserId.New();

    private readonly OrgUnit _branch;

    private readonly Position _cashier;

    private readonly Position _teller;

    public AssignmentTests()
    {
        _branch = OrgUnit.Create(null, "PV", "Agence de Pétion-Ville", "Agence", codeTaken: false, _admin, _now).Value;
        _cashier = Position.Create(_branch, "CAI-PV", "Caissier", null, codeTaken: false, _admin, _now).Value;
        _teller = Position.Create(_branch, "GUI-PV", "Guichetier", null, codeTaken: false, _admin, _now).Value;
    }

    // Start

    [Fact]
    public void Start_WithoutDates_StartsNow_WithNoEnd_AndRaisesItsStart()
    {
        var assignment = Started(_cashier, AssignmentKind.Primary);

        Assert.Equal((_cashier.Id, _marie, AssignmentKind.Primary, _now, (DateTimeOffset?)null),
            (assignment.PositionId, assignment.UserId, assignment.Kind, assignment.StartsAt, assignment.EndsAt));
        var started = Assert.IsType<AssignmentStarted>(Assert.Single(Events(assignment)));
        Assert.Equal(
            new AssignmentStarted(
                assignment.Id, _cashier.Reference(), _branch.Reference(), _marie, "Marie", AssignmentKind.Primary, _now, null, _admin, _now)
            {
                FactId = started.FactId,
            },
            started);
    }

    [Fact]
    public void Start_KeepsItsDates_InUtc_ToTheMicrosecond_InThePastOrTheFuture()
    {
        var start = new DateTimeOffset(2025, 3, 1, 8, 0, 0, TimeSpan.FromHours(-5)).AddTicks(1234567);
        var end = new DateTimeOffset(2027, 6, 30, 0, 0, 0, TimeSpan.FromHours(-4)).AddTicks(9);

        var assignment = Started(_cashier, AssignmentKind.Acting, start, end);

        Assert.Equal(new DateTimeOffset(2025, 3, 1, 13, 0, 0, TimeSpan.Zero).AddTicks(1234560), assignment.StartsAt);
        Assert.Equal(new DateTimeOffset(2027, 6, 30, 4, 0, 0, TimeSpan.Zero), assignment.EndsAt);
        Assert.Equal(TimeSpan.Zero, assignment.StartsAt.Offset);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Start_WithAnEndNotAfterItsStart_ReturnsEndNotAfterStart(int days)
    {
        var start = _now.AddDays(10);

        Assert.Equal(OrganizationErrors.EndNotAfterStart, Start(_cashier, AssignmentKind.Acting, start, start.AddDays(days)).Error);
        Assert.Equal(OrganizationErrors.EndNotAfterStart, Start(_cashier, AssignmentKind.Acting, null, _now.AddTicks(9)).Error);
    }

    [Fact]
    public void Start_OnAnArchivedPosition_ReturnsPositionArchived()
    {
        Assert.True(_teller.Archive(_branch, hasHolder: false, hasActiveReport: false, _admin, _now).IsSuccess);

        Assert.Equal(OrganizationErrors.PositionArchived, Start(_teller, AssignmentKind.Acting).Error);
    }

    [Fact]
    public void Start_ForADeactivatedUser_ReturnsUserDeactivated()
    {
        var result = Assignment.Start(
            _cashier, _branch, _marie, "Marie", userDeactivated: true, AssignmentKind.Acting, null, null, replacePrimary: false, [], _admin, _now);

        Assert.Equal(OrganizationErrors.AssignmentUserDeactivated, result.Error);
    }

    [Fact]
    public void Start_ASecondPrimaryThatOverlaps_ReturnsPrimaryExists_AndChangesNothing()
    {
        var current = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1)));
        var future = Fresh(Started(_teller, AssignmentKind.Primary, _now.AddMonths(6), _now.AddMonths(7)));

        Assert.Equal(OrganizationErrors.PrimaryExists, Start(_teller, AssignmentKind.Primary, held: Held(current)).Error);
        Assert.Equal(OrganizationErrors.PrimaryExists, Start(_cashier, AssignmentKind.Primary, _now.AddMonths(6).AddDays(5), held: Held(future)).Error);
        Assert.Null(current.EndsAt);
        Assert.Empty(Events(current));
    }

    [Fact]
    public void Start_APrimaryThatDoesntOverlap_OrAnActing_IsAllowed_BesideAPrimary()
    {
        // The end is excluded, so a primary that ends when another starts doesn't overlap it.
        var ending = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1), _now.AddMonths(1)));
        var withdrawn = Fresh(Started(_teller, AssignmentKind.Primary, _now.AddMonths(2)));
        Assert.True(withdrawn.End(_teller, _branch, "Marie", null, _admin, _now).IsSuccess);

        Assert.True(Start(_teller, AssignmentKind.Primary, _now.AddMonths(1), held: Held(ending, withdrawn)).IsSuccess);
        Assert.True(Start(_teller, AssignmentKind.Acting, held: Held(ending)).IsSuccess);
    }

    [Fact]
    public void Start_ReplacingThePrimary_EndsItAtTheNewStart_AndRaisesItsEnd_ReplacedByTheNewOne()
    {
        var current = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1)));
        var start = _now.AddDays(7);

        var assignment = Start(_teller, AssignmentKind.Primary, start, replacePrimary: true, held: Held(current)).Value;

        Assert.Equal(start, current.EndsAt);
        var ended = Assert.IsType<AssignmentEnded>(Assert.Single(Events(current)));
        Assert.Equal(
            new AssignmentEnded(
                current.Id, _cashier.Reference(), _branch.Reference(), _marie, "Marie", AssignmentKind.Primary, _now.AddYears(-1), null, start,
                assignment.Id, _admin, _now)
            {
                FactId = ended.FactId,
            },
            ended);
        Assert.IsType<AssignmentStarted>(Assert.Single(Events(assignment)));
    }

    [Fact]
    public void Start_ReplacingThePrimary_OfTheSamePosition_IsAllowed_AndAnActingIsLeftAsItIs()
    {
        var current = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1)));
        var acting = Fresh(Started(_teller, AssignmentKind.Acting, _now.AddMonths(-1)));

        Assert.True(Start(_cashier, AssignmentKind.Primary, _now.AddDays(1), replacePrimary: true, held: Held(current, acting)).IsSuccess);

        Assert.Equal(_now.AddDays(1), current.EndsAt);
        Assert.Null(acting.EndsAt);
        Assert.Empty(Events(acting));
    }

    [Fact]
    public void Start_ReplacingAPrimaryThatStartsAtOrAfterTheNewStart_ReturnsPrimaryExists_AndEndsNothing()
    {
        var current = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1), _now.AddMonths(1)));
        var next = Fresh(Started(_teller, AssignmentKind.Primary, _now.AddMonths(1)));

        Assert.Equal(
            OrganizationErrors.PrimaryExists,
            Start(_teller, AssignmentKind.Primary, _now.AddDays(1), replacePrimary: true, held: Held(current, next)).Error);
        Assert.Equal(OrganizationErrors.PrimaryExists, Start(_teller, AssignmentKind.Primary, _now.AddMonths(1), replacePrimary: true, held: Held(next)).Error);
        Assert.Equal(_now.AddMonths(1), current.EndsAt);
        Assert.Empty(Events(current));
        Assert.Empty(Events(next));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    public void Start_ReplacingAPrimaryThatHasEnded_ReturnsPrimaryExists_AndKeepsItsEnd(int endedDaysAgo)
    {
        var ended = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1), _now.AddDays(endedDaysAgo)));

        Assert.Equal(
            OrganizationErrors.PrimaryExists,
            Start(_teller, AssignmentKind.Primary, _now.AddDays(-10), replacePrimary: true, held: Held(ended)).Error);
        Assert.Equal(_now.AddDays(endedDaysAgo), ended.EndsAt);
        Assert.Empty(Events(ended));
    }

    [Fact]
    public void Start_ReplacingAPrimaryThatEndsLater_FromAStartInThePast_EndsItAtTheNewStart()
    {
        var current = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1), _now.AddDays(5)));

        Assert.True(Start(_teller, AssignmentKind.Primary, _now.AddDays(-10), replacePrimary: true, held: Held(current)).IsSuccess);

        Assert.Equal(_now.AddDays(-10), current.EndsAt);
        Assert.IsType<AssignmentEnded>(Assert.Single(Events(current)));
    }

    [Fact]
    public void Start_ReplacePrimary_ForAnActing_ReplacesNothing()
    {
        var current = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1)));

        Assert.True(Start(_teller, AssignmentKind.Acting, replacePrimary: true, held: Held(current)).IsSuccess);

        Assert.Null(current.EndsAt);
    }

    [Theory]
    [InlineData(AssignmentKind.Primary, AssignmentKind.Acting)]
    [InlineData(AssignmentKind.Acting, AssignmentKind.Acting)]
    [InlineData(AssignmentKind.Acting, AssignmentKind.Primary)]
    public void Start_OnAPositionTheUserAlreadyHoldsThen_ReturnsAlreadyHolder(AssignmentKind held, AssignmentKind kind)
    {
        var current = Fresh(Started(_cashier, held, _now.AddMonths(-1), _now.AddMonths(1)));

        Assert.Equal(OrganizationErrors.AlreadyHolder, Start(_cashier, kind, _now.AddDays(20), held: Held(current)).Error);
        Assert.True(Start(_cashier, kind, _now.AddMonths(1), held: Held(current)).IsSuccess);
    }

    [Fact]
    public void Start_GivenAnotherUsersAssignment_OrAnotherUnit_Throws()
    {
        var others = Fresh(Assignment.Start(
            _cashier, _branch, UserId.New(), "Jean", userDeactivated: false, AssignmentKind.Primary, null, null, false, [], _admin, _now).Value);
        var otherUnit = OrgUnit.Create(null, "CAP", "Agence du Cap-Haïtien", "Agence", codeTaken: false, _admin, _now).Value;

        Assert.Throws<ArgumentException>(() => Start(_teller, AssignmentKind.Acting, held: Held(others)));
        Assert.Throws<ArgumentException>(() => Assignment.Start(
            _cashier, otherUnit, _marie, "Marie", userDeactivated: false, AssignmentKind.Acting, null, null, false, [], _admin, _now));
    }

    // End

    [Fact]
    public void End_WithoutAnInstant_EndsItNow_AndRaisesItsEndBeforeAndAfter()
    {
        var assignment = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1), _now.AddMonths(3)));
        var later = _now.AddTicks(1234567);

        Assert.True(assignment.End(_cashier, _branch, "Marie Joseph", null, _admin, later).IsSuccess);

        Assert.Equal(Assignment.Instant(later), assignment.EndsAt);
        var ended = Assert.IsType<AssignmentEnded>(Assert.Single(Events(assignment)));
        Assert.Equal(
            new AssignmentEnded(
                assignment.Id, _cashier.Reference(), _branch.Reference(), _marie, "Marie Joseph", AssignmentKind.Primary, _now.AddYears(-1),
                _now.AddMonths(3), Assignment.Instant(later), null, _admin, later)
            {
                FactId = ended.FactId,
            },
            ended);
    }

    [Fact]
    public void End_AtAnInstant_InThePastOrTheFuture_EndsItThen()
    {
        var past = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddYears(-1)));
        var future = Fresh(Started(_teller, AssignmentKind.Acting, _now.AddDays(-1)));

        Assert.True(past.End(_cashier, _branch, "Marie", _now.AddDays(-3), _admin, _now).IsSuccess);
        Assert.True(future.End(_teller, _branch, "Marie", _now.AddMonths(2), _admin, _now).IsSuccess);

        Assert.Equal((_now.AddDays(-3), _now.AddMonths(2)), (past.EndsAt, future.EndsAt));
    }

    [Fact]
    public void End_LaterThanItsCurrentEnd_ReturnsEndAfterCurrent_AndTheSameEnd_ChangesNothing()
    {
        var assignment = Fresh(Started(_cashier, AssignmentKind.Acting, _now.AddDays(-1), _now.AddMonths(1)));

        Assert.Equal(OrganizationErrors.EndAfterCurrent, assignment.End(_cashier, _branch, "Marie", _now.AddMonths(2), _admin, _now).Error);
        Assert.True(assignment.End(_cashier, _branch, "Marie", _now.AddMonths(1), _admin, _now).IsSuccess);

        Assert.Equal(_now.AddMonths(1), assignment.EndsAt);
        Assert.Empty(Events(assignment));
    }

    [Fact]
    public void End_OfAnAssignmentThatHasEnded_OrWasWithdrawn_ReturnsEnded()
    {
        var ended = Fresh(Started(_cashier, AssignmentKind.Acting, _now.AddMonths(-2), _now.AddMonths(-1)));
        var endsNow = Fresh(Started(_teller, AssignmentKind.Acting, _now.AddMonths(-2), _now));
        var withdrawn = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddMonths(1)));
        Assert.True(withdrawn.End(_cashier, _branch, "Marie", null, _admin, _now).IsSuccess);

        Assert.Equal(OrganizationErrors.AssignmentEnded, ended.End(_cashier, _branch, "Marie", _now.AddMonths(-3), _admin, _now).Error);
        Assert.Equal(OrganizationErrors.AssignmentEnded, endsNow.End(_teller, _branch, "Marie", null, _admin, _now).Error);
        Assert.Equal(OrganizationErrors.AssignmentEnded, withdrawn.End(_cashier, _branch, "Marie", null, _admin, _now).Error);
    }

    [Fact]
    public void End_OfAnAssignmentThatHasntStarted_AtOrBeforeItsStart_WithdrawsIt()
    {
        var now = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddMonths(1)));
        var before = Fresh(Started(_teller, AssignmentKind.Acting, _now.AddMonths(1), _now.AddMonths(2)));

        Assert.True(now.End(_cashier, _branch, "Marie", null, _admin, _now).IsSuccess);
        Assert.True(before.End(_teller, _branch, "Marie", _now.AddDays(1), _admin, _now).IsSuccess);

        Assert.Equal((_now.AddMonths(1), true), (now.EndsAt!.Value, now.IsWithdrawn));
        Assert.Equal((_now.AddMonths(1), true), (before.EndsAt!.Value, before.IsWithdrawn));
        Assert.Equal(_now.AddMonths(1), Assert.IsType<AssignmentEnded>(Assert.Single(Events(now))).EndsAt);
        Assert.False(now.Overlaps(_now, null));
    }

    [Fact]
    public void End_OfAStartedAssignment_AtOrBeforeItsStart_ReturnsEndNotAfterStart()
    {
        var assignment = Fresh(Started(_cashier, AssignmentKind.Primary, _now.AddDays(-1)));

        Assert.Equal(OrganizationErrors.EndNotAfterStart, assignment.End(_cashier, _branch, "Marie", _now.AddDays(-1), _admin, _now).Error);
        Assert.Equal(OrganizationErrors.EndNotAfterStart, assignment.End(_cashier, _branch, "Marie", _now.AddDays(-2), _admin, _now).Error);
        Assert.Null(assignment.EndsAt);
    }

    [Fact]
    public void End_GivenAnotherPositionOrUnit_Throws()
    {
        var assignment = Started(_cashier, AssignmentKind.Primary);
        var otherUnit = OrgUnit.Create(null, "CAP", "Agence du Cap-Haïtien", "Agence", codeTaken: false, _admin, _now).Value;

        Assert.Throws<ArgumentException>(() => assignment.End(_teller, _branch, "Marie", null, _admin, _now));
        Assert.Throws<ArgumentException>(() => assignment.End(_cashier, otherUnit, "Marie", null, _admin, _now));
    }

    // State (B5)

    [Theory]
    [InlineData(-60, null, "Current")]
    [InlineData(0, null, "Current")]
    [InlineData(-60, 1, "Current")]
    [InlineData(1, null, "Future")]
    [InlineData(1, 60, "Future")]
    [InlineData(-60, 0, "Past")]
    [InlineData(-60, -1, "Past")]
    [InlineData(-60, -60, "Withdrawn")]
    [InlineData(60, 60, "Withdrawn")]
    [InlineData(0, 0, "Withdrawn")]
    public void StateAt_IsWhereTheAssignmentStands_TheEndExcluded(int startsInMinutes, int? endsInMinutes, string expected)
    {
        var endsAt = endsInMinutes is { } minutes ? _now.AddMinutes(minutes) : (DateTimeOffset?)null;

        Assert.Equal(Enum.Parse<AssignmentState>(expected), Assignment.StateAt(_now.AddMinutes(startsInMinutes), endsAt, _now));
    }

    private Result<Assignment> Start(
        Position position,
        AssignmentKind kind,
        DateTimeOffset? startsAt = null,
        DateTimeOffset? endsAt = null,
        bool replacePrimary = false,
        IReadOnlyCollection<HeldPosition>? held = null) =>
        Assignment.Start(position, _branch, _marie, "Marie", userDeactivated: false, kind, startsAt, endsAt, replacePrimary, held ?? [], _admin, _now);

    private Assignment Started(Position position, AssignmentKind kind, DateTimeOffset? startsAt = null, DateTimeOffset? endsAt = null) =>
        Start(position, kind, startsAt, endsAt).Value;

    private List<HeldPosition> Held(params Assignment[] assignments) =>
        [.. assignments.Select(assignment => new HeldPosition(assignment, assignment.PositionId == _cashier.Id ? _cashier : _teller, _branch))];

    // As an assignment loaded from the database: its earlier events are already published.
    private static Assignment Fresh(Assignment assignment)
    {
        ((IHasIntegrationEvents)assignment).ClearIntegrationEvents();
        return assignment;
    }

    private static IReadOnlyList<IIntegrationEvent> Events(AggregateRoot aggregate) => ((IHasIntegrationEvents)aggregate).IntegrationEvents;
}
