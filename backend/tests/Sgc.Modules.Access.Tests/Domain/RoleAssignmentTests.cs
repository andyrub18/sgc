using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Access.Domain;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Tests.Domain;

/// <summary>
/// The rules of a role assignment (task C4): what granting, changing the end and revoking do, the facts they raise, and what they refuse,
/// last-admin protection (ADR-0028) included.
/// </summary>
public sealed class RoleAssignmentTests
{
    private const string Structure = "organization.structure.manage";

    private const string AuditRead = "audit.read";

    private static readonly DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static readonly string[] _catalog = [Structure, AuditRead];

    private readonly UserId _admin = UserId.New();

    private readonly Role _role = Role.Create("Responsable d'agence", "", [Structure, AuditRead], _catalog, nameTaken: false, UserId.New(), _now).Value;

    private readonly Role _tenantAdmin = Role.CreateTenantAdmin("Administrateur", "", _catalog, nameTaken: false, createdBy: null, _now).Value;

    private readonly PrincipalReference _marie = new(PrincipalType.User, Guid.CreateVersion7(), "Marie Joseph", Code: null);

    private readonly PrincipalReference _director = new(PrincipalType.Position, Guid.CreateVersion7(), "Directrice d'agence", "DIR-PV");

    private readonly OrgUnitReference _branch = new(OrgUnitId.New(), "PV", "Agence de Pétion-Ville");

    // Grant

    [Fact]
    public void Grant_AtTenantScope_StartsNow_WithNoEnd_ByDefault_AndRaisesTheGrant()
    {
        var assignment = Granted(_role, _marie, unit: null);

        Assert.Equal(
            (_role.Id, PrincipalType.User, _marie.Id, (OrgUnitId?)null, false, _now, (DateTimeOffset?)null),
            (assignment.RoleId, assignment.PrincipalType, assignment.PrincipalId, assignment.UnitId, assignment.IncludeSubUnits, assignment.ValidFrom,
             assignment.ValidTo));
        var granted = Assert.IsType<RoleAssignmentGranted>(Assert.Single(Events(assignment)));
        var details = new RoleAssignmentDetails(new RoleReference(_role.Id, "Responsable d'agence"), _marie, null, false, _now);
        Assert.Equal(new RoleAssignmentGranted(assignment.Id, details, null, _admin, _now) { FactId = granted.FactId }, granted);
    }

    [Fact]
    public void Grant_OnAUnitAndItsSubUnits_ToAPosition_KeepsItsDatesInUtc_ToTheMicrosecond()
    {
        var from = new DateTimeOffset(2025, 3, 1, 8, 0, 0, TimeSpan.FromHours(-5)).AddTicks(1234567);
        var to = new DateTimeOffset(2030, 6, 30, 0, 0, 0, TimeSpan.FromHours(-4));

        var assignment = Granted(_role, _director, _branch, includeSubUnits: true, validFrom: from, validTo: to);

        Assert.Equal(
            (PrincipalType.Position, (OrgUnitId?)_branch.Id, true),
            (assignment.PrincipalType, assignment.UnitId, assignment.IncludeSubUnits));
        Assert.Equal(new DateTimeOffset(2025, 3, 1, 13, 0, 0, TimeSpan.Zero).AddTicks(1234560), assignment.ValidFrom);
        Assert.Equal(new DateTimeOffset(2030, 6, 30, 4, 0, 0, TimeSpan.Zero), assignment.ValidTo);
        Assert.Equal((TimeSpan.Zero, TimeSpan.Zero), (assignment.ValidFrom.Offset, assignment.ValidTo!.Value.Offset));
    }

    [Fact]
    public void Grant_OfTenantAdmin_OnAUnit_ReturnsTenantScopeOnly()
    {
        Assert.Equal(AccessErrors.RoleAssignmentTenantScopeOnly, Grant(_tenantAdmin, _marie, _branch).Error);
        Assert.True(Grant(_tenantAdmin, _marie, unit: null).IsSuccess);
    }

    [Fact]
    public void Grant_ToADeactivatedUser_OrAnArchivedPosition_OrOnAnArchivedUnit_IsRefused()
    {
        Assert.Equal(AccessErrors.RoleAssignmentUserDeactivated, Grant(_role, _marie, unit: null, principalInactive: true).Error);
        Assert.Equal(AccessErrors.RoleAssignmentPositionArchived, Grant(_role, _director, unit: null, principalInactive: true).Error);
        Assert.Equal(AccessErrors.RoleAssignmentUnitArchived, Grant(_role, _marie, _branch, unitArchived: true).Error);
    }

    [Fact]
    public void Grant_WithAnEndAtOrBeforeItsStart_ReturnsEndNotAfterStart_AndWithAnEndInThePast_ReturnsEndInPast()
    {
        var future = _now.AddDays(10);

        Assert.Equal(AccessErrors.RoleAssignmentEndNotAfterStart, Grant(_role, _marie, null, validFrom: future, validTo: future).Error);
        Assert.Equal(AccessErrors.RoleAssignmentEndNotAfterStart, Grant(_role, _marie, null, validFrom: future, validTo: future.AddDays(-1)).Error);
        Assert.Equal(AccessErrors.RoleAssignmentEndInPast, Grant(_role, _marie, null, validFrom: _now.AddDays(-10), validTo: _now.AddDays(-1)).Error);
        Assert.True(Grant(_role, _marie, null, validFrom: _now.AddDays(-10), validTo: _now).IsSuccess);
    }

    [Fact]
    public void Grant_ThatOverlapsTheSameGrant_ReturnsAlreadyAssigned_ButOneAfterItsEnd_OrAfterAWithdrawnOne_IsGranted()
    {
        var current = Granted(_role, _marie, _branch, validTo: _now.AddDays(30));
        var withdrawn = Granted(_role, _marie, _branch, validFrom: _now.AddDays(60), validTo: _now.AddDays(90));
        withdrawn.Revoke(_role, _marie, _branch, isLastAdmin: false, _admin, _now);

        Assert.Equal(AccessErrors.RoleAssignmentAlreadyAssigned, Grant(_role, _marie, _branch, sameGrants: [current]).Error);
        Assert.Equal(AccessErrors.RoleAssignmentAlreadyAssigned, Grant(_role, _marie, _branch, validFrom: _now.AddDays(29), sameGrants: [current]).Error);
        Assert.True(Grant(_role, _marie, _branch, validFrom: _now.AddDays(30), sameGrants: [current]).IsSuccess);
        Assert.True(Grant(_role, _marie, _branch, validFrom: _now.AddDays(70), sameGrants: [current, withdrawn]).IsSuccess);
    }

    [Fact]
    public void Grant_WithSubUnitsAtTenantScope_OrWithAnotherGrantAmongTheSame_Throws()
    {
        var onTheTenant = Granted(_role, _marie, unit: null);

        Assert.Throws<ArgumentException>(() => Grant(_role, _marie, unit: null, includeSubUnits: true));
        Assert.Throws<ArgumentException>(() => Grant(_role, _marie, _branch, sameGrants: [onTheTenant]));
        Assert.Throws<ArgumentException>(() => Grant(_role, _director, unit: null, sameGrants: [onTheTenant]));
        Assert.Throws<ArgumentException>(() => Grant(_tenantAdmin, _marie, unit: null, sameGrants: [onTheTenant]));
    }

    // Change the end

    [Theory]
    [InlineData(60)] // later
    [InlineData(5)] // earlier
    [InlineData(null)] // no end
    public void ChangeEnd_OfOneThatHasntEnded_SetsTheNewEnd_AndRaisesTheChangeWithItsEndBeforeAndAfter(int? days)
    {
        var assignment = Fresh(Granted(_role, _marie, _branch, validFrom: _now.AddDays(-1), validTo: _now.AddDays(30)));
        var end = days is { } value ? _now.AddDays(value) : (DateTimeOffset?)null;

        Assert.True(assignment.ChangeEnd(_role, _marie, _branch, end, [], isLastAdmin: false, _admin, _now).IsSuccess);

        Assert.Equal(end, assignment.ValidTo);
        var changed = Assert.IsType<RoleAssignmentChanged>(Assert.Single(Events(assignment)));
        var details = new RoleAssignmentDetails(new RoleReference(_role.Id, _role.Name), _marie, _branch, false, _now.AddDays(-1));
        Assert.Equal(new RoleAssignmentChanged(assignment.Id, details, _now.AddDays(30), end, _admin, _now) { FactId = changed.FactId }, changed);
    }

    [Fact]
    public void ChangeEnd_ToTheCurrentEnd_ChangesNothing_AndRaisesNothing()
    {
        var assignment = Fresh(Granted(_role, _marie, unit: null, validTo: _now.AddDays(30)));

        Assert.True(assignment.ChangeEnd(_role, _marie, null, _now.AddDays(30).ToOffset(TimeSpan.FromHours(-5)), [], isLastAdmin: false, _admin, _now).IsSuccess);

        Assert.Empty(Events(assignment));
    }

    [Fact]
    public void ChangeEnd_OfOneThatHasEnded_OrWasWithdrawn_ReturnsEnded()
    {
        var ended = Fresh(Granted(_role, _marie, unit: null, validFrom: _now.AddDays(-10), validTo: _now.AddDays(1)));
        var withdrawn = Granted(_role, _marie, unit: null, validFrom: _now.AddDays(5));
        withdrawn.Revoke(_role, _marie, null, isLastAdmin: false, _admin, _now);
        withdrawn = Fresh(withdrawn);

        Assert.Equal(AccessErrors.RoleAssignmentEnded, ended.ChangeEnd(_role, _marie, null, null, [], isLastAdmin: false, _admin, _now.AddDays(1)).Error);
        Assert.Equal(AccessErrors.RoleAssignmentEnded, withdrawn.ChangeEnd(_role, _marie, null, null, [], isLastAdmin: false, _admin, _now).Error);
        Assert.Empty(Events(ended));
        Assert.Empty(Events(withdrawn));
    }

    [Fact]
    public void ChangeEnd_ToThePast_ReturnsEndInPast_AndBeforeAFutureStart_ReturnsEndNotAfterStart()
    {
        var started = Granted(_role, _marie, unit: null, validFrom: _now.AddDays(-10));
        var future = Granted(_role, _marie, unit: null, validFrom: _now.AddDays(10));

        Assert.Equal(AccessErrors.RoleAssignmentEndInPast, started.ChangeEnd(_role, _marie, null, _now.AddDays(-1), [], isLastAdmin: false, _admin, _now).Error);
        Assert.Equal(
            AccessErrors.RoleAssignmentEndNotAfterStart, future.ChangeEnd(_role, _marie, null, _now.AddDays(10), [], isLastAdmin: false, _admin, _now).Error);
        Assert.True(started.ChangeEnd(_role, _marie, null, _now, [], isLastAdmin: false, _admin, _now).IsSuccess);
    }

    [Fact]
    public void ChangeEnd_OfTheLastAdmin_ReturnsLastAdmin_ForAnyEnd()
    {
        var assignment = Fresh(Granted(_tenantAdmin, _marie, unit: null, validFrom: _now.AddDays(-1)));

        Assert.Equal(
            AccessErrors.RoleAssignmentLastAdmin, assignment.ChangeEnd(_tenantAdmin, _marie, null, _now.AddYears(5), [], isLastAdmin: true, _admin, _now).Error);
        Assert.True(assignment.ChangeEnd(_tenantAdmin, _marie, null, null, [], isLastAdmin: true, _admin, _now).IsSuccess);
        Assert.Null(assignment.ValidTo);
        Assert.Empty(Events(assignment));
    }

    [Fact]
    public void ChangeEnd_ThatWouldOverlapAnotherSameGrant_ReturnsAlreadyAssigned_ButAnEndBeforeIt_IsSet()
    {
        var first = Granted(_role, _marie, _branch, validTo: _now.AddDays(30));
        var later = Granted(_role, _marie, _branch, validFrom: _now.AddDays(60));
        first = Fresh(first);

        Assert.Equal(AccessErrors.RoleAssignmentAlreadyAssigned, first.ChangeEnd(_role, _marie, _branch, null, [first, later], isLastAdmin: false, _admin, _now).Error);
        Assert.Equal(
            AccessErrors.RoleAssignmentAlreadyAssigned, first.ChangeEnd(_role, _marie, _branch, _now.AddDays(61), [first, later], isLastAdmin: false, _admin, _now).Error);
        Assert.Empty(Events(first));
        Assert.True(first.ChangeEnd(_role, _marie, _branch, _now.AddDays(60), [first, later], isLastAdmin: false, _admin, _now).IsSuccess);
        Assert.Throws<ArgumentException>(() => first.ChangeEnd(_role, _marie, _branch, null, [Granted(_role, _marie, null)], isLastAdmin: false, _admin, _now));
    }

    // Revoke

    [Fact]
    public void Revoke_OfACurrentOne_EndsItNow_AndRaisesTheRevocation()
    {
        var assignment = Fresh(Granted(_role, _director, _branch, validFrom: _now.AddDays(-1), validTo: _now.AddDays(30)));
        var at = _now.AddTicks(15); // cut to the microsecond

        Assert.True(assignment.Revoke(_role, _director, _branch, isLastAdmin: false, _admin, at).IsSuccess);

        Assert.Equal(_now.AddTicks(10), assignment.ValidTo);
        Assert.Equal(RoleAssignmentState.Past, RoleAssignment.StateAt(assignment.ValidFrom, assignment.ValidTo, at));
        var revoked = Assert.IsType<RoleAssignmentRevoked>(Assert.Single(Events(assignment)));
        var details = new RoleAssignmentDetails(new RoleReference(_role.Id, _role.Name), _director, _branch, false, _now.AddDays(-1));
        Assert.Equal(new RoleAssignmentRevoked(assignment.Id, details, _now.AddDays(30), _now.AddTicks(10), _admin, at) { FactId = revoked.FactId }, revoked);
    }

    [Fact]
    public void Revoke_OfAFutureOne_EndsItAtItsStart_SoItNeverGivesTheRole()
    {
        var assignment = Fresh(Granted(_role, _marie, unit: null, validFrom: _now.AddDays(10)));

        Assert.True(assignment.Revoke(_role, _marie, null, isLastAdmin: false, _admin, _now).IsSuccess);

        Assert.Equal(_now.AddDays(10), assignment.ValidTo);
        Assert.True(assignment.IsWithdrawn);
        Assert.Equal(RoleAssignmentState.Withdrawn, RoleAssignment.StateAt(assignment.ValidFrom, assignment.ValidTo, _now));
        Assert.Equal(_now.AddDays(10), Assert.IsType<RoleAssignmentRevoked>(Assert.Single(Events(assignment))).ValidTo);
    }

    [Fact]
    public void Revoke_OfOneThatHasEnded_ReturnsEnded_AndOfTheLastAdmin_ReturnsLastAdmin()
    {
        var ended = Fresh(Granted(_role, _marie, unit: null, validFrom: _now.AddDays(-10), validTo: _now.AddDays(1)));
        var admin = Fresh(Granted(_tenantAdmin, _marie, unit: null, validFrom: _now.AddDays(-1)));

        Assert.Equal(AccessErrors.RoleAssignmentEnded, ended.Revoke(_role, _marie, null, isLastAdmin: false, _admin, _now.AddDays(2)).Error);
        Assert.Equal(AccessErrors.RoleAssignmentLastAdmin, admin.Revoke(_tenantAdmin, _marie, null, isLastAdmin: true, _admin, _now).Error);
        Assert.Null(admin.ValidTo);
        Assert.Empty(Events(ended));
        Assert.Empty(Events(admin));
    }

    // Last-admin protection

    [Fact]
    public void CountsAsAdmin_OnlyTenantAdmin_ToAnActiveUser_Started_WithNoEnd()
    {
        var counts = Granted(_tenantAdmin, _marie, unit: null, validFrom: _now.AddDays(-1));
        var future = Granted(_tenantAdmin, _marie, unit: null, validFrom: _now.AddDays(1));
        var ending = Granted(_tenantAdmin, _marie, unit: null, validFrom: _now.AddDays(-1), validTo: _now.AddYears(1));
        var position = Granted(_tenantAdmin, _director, unit: null, validFrom: _now.AddDays(-1));
        var otherRole = Granted(_role, _marie, unit: null, validFrom: _now.AddDays(-1));

        Assert.True(counts.CountsAsAdminAt(_tenantAdmin, userActive: true, _now));
        Assert.False(counts.CountsAsAdminAt(_tenantAdmin, userActive: false, _now));
        Assert.False(future.CountsAsAdminAt(_tenantAdmin, userActive: true, _now));
        Assert.True(future.CountsAsAdminAt(_tenantAdmin, userActive: true, _now.AddDays(1)));
        Assert.False(ending.CountsAsAdminAt(_tenantAdmin, userActive: true, _now));
        Assert.False(position.CountsAsAdminAt(_tenantAdmin, userActive: true, _now));
        Assert.False(otherRole.CountsAsAdminAt(_role, userActive: true, _now));
        Assert.Throws<ArgumentException>(() => counts.CountsAsAdminAt(_role, userActive: true, _now));
    }

    // State and names

    [Fact]
    public void StateAt_TellsFutureCurrentPastAndWithdrawn_TheEndExcluded()
    {
        Assert.Equal(RoleAssignmentState.Future, RoleAssignment.StateAt(_now.AddTicks(10), null, _now));
        Assert.Equal(RoleAssignmentState.Current, RoleAssignment.StateAt(_now, null, _now));
        Assert.Equal(RoleAssignmentState.Current, RoleAssignment.StateAt(_now.AddDays(-1), _now.AddTicks(10), _now));
        Assert.Equal(RoleAssignmentState.Past, RoleAssignment.StateAt(_now.AddDays(-1), _now, _now));
        Assert.Equal(RoleAssignmentState.Withdrawn, RoleAssignment.StateAt(_now.AddDays(1), _now.AddDays(1), _now));
    }

    [Fact]
    public void AChangeOrARevoke_WithAnotherRole_PrincipalOrUnit_Throws()
    {
        var assignment = Granted(_role, _marie, _branch);
        OrgUnitReference otherUnit = new(OrgUnitId.New(), "CAP", "Agence du Cap-Haïtien");

        Assert.Throws<ArgumentException>(() => assignment.Revoke(_tenantAdmin, _marie, _branch, isLastAdmin: false, _admin, _now));
        Assert.Throws<ArgumentException>(() => assignment.Revoke(_role, _director, _branch, isLastAdmin: false, _admin, _now));
        Assert.Throws<ArgumentException>(() => assignment.Revoke(_role, _marie, null, isLastAdmin: false, _admin, _now));
        Assert.Throws<ArgumentException>(() => assignment.ChangeEnd(_role, _marie, otherUnit, null, [], isLastAdmin: false, _admin, _now));
    }

    private Result<RoleAssignment> Grant(
        Role role,
        PrincipalReference principal,
        OrgUnitReference? unit,
        bool principalInactive = false,
        bool unitArchived = false,
        bool includeSubUnits = false,
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validTo = null,
        RoleAssignment[]? sameGrants = null) =>
        RoleAssignment.Grant(
            role, principal, principalInactive, unit, unitArchived, includeSubUnits, validFrom, validTo, sameGrants ?? [], _admin, _now);

    private RoleAssignment Granted(
        Role role,
        PrincipalReference principal,
        OrgUnitReference? unit,
        bool includeSubUnits = false,
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validTo = null) =>
        Grant(role, principal, unit, includeSubUnits: includeSubUnits, validFrom: validFrom, validTo: validTo).Value;

    private static RoleAssignment Fresh(RoleAssignment assignment)
    {
        ((IHasIntegrationEvents)assignment).ClearIntegrationEvents();
        return assignment;
    }

    private static IReadOnlyList<IIntegrationEvent> Events(RoleAssignment assignment) => ((IHasIntegrationEvents)assignment).IntegrationEvents;
}
