using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Access.Infrastructure.Authorization;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Access.Tests.Authorization;

/// <summary>
/// What a user's effective assignments give (ADR-0007, ADR-0028; Phase 1 tasks C5, C6): each permission as its reach says, within the assignments' scopes,
/// while they're in force.
/// </summary>
public sealed class EffectiveAssignmentsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    // A bank, one of its branches, a team of that branch, and another branch, with 32-digit labels as IOrganizationQueries writes paths.
    private static readonly string _bank = Label(1);
    private static readonly string _branch = $"{_bank}.{Label(2)}";
    private static readonly string _team = $"{_branch}.{Label(3)}";
    private static readonly string _sibling = $"{_bank}.{Label(4)}";

    private static readonly PermissionDefinition _structure = new("organization.structure.manage", "organization", PermissionReach.OrgUnit);
    private static readonly PermissionDefinition _assignments = new("organization.assignments.manage", "organization", PermissionReach.OrgUnit);
    private static readonly PermissionDefinition _auditRead = new("audit.read", "audit", PermissionReach.Tenant);
    private static readonly PermissionDefinition _ownAccount = new("identity.me.manage", "identity", PermissionReach.EveryUser);

    [Fact]
    public void AnEveryUserPermission_IsHeld_WithoutAnyAssignment()
    {
        var none = new EffectiveAssignments([]);

        Assert.True(none.Holds(_ownAccount, _now));
        Assert.True(IsHeldOn(none, _ownAccount, _team));
        Assert.False(none.Holds(_structure, _now));
        Assert.False(none.Holds(_auditRead, _now));
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("bank", true, false)]
    [InlineData("team", false, false)]
    public void ATenantPermission_IsHeld_OnlyThroughAnAssignmentAtTenantScope(string? scope, bool includeSubUnits, bool held)
    {
        // ADR-0028: an Auditor of one branch doesn't read the whole tenant's audit log.
        var assignments = Of(Current([_auditRead.Name, _structure.Name], Path(scope), includeSubUnits));

        Assert.Equal(held, assignments.Holds(_auditRead, _now));
        Assert.Equal(held, IsHeldOn(assignments, _auditRead, _team));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("bank", true)]
    [InlineData("branch", false)]
    [InlineData("team", false)]
    [InlineData("sibling", true)]
    public void AnOrgUnitPermission_IsHeldAtAnEndpoint_InAnyScope(string? scope, bool includeSubUnits)
    {
        // The endpoint's coarse check (ADR-0007): the handler then checks the resource's unit.
        var assignments = Of(Current([_structure.Name], Path(scope), includeSubUnits));

        Assert.True(assignments.Holds(_structure, _now));
        Assert.False(assignments.Holds(_assignments, _now));
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("team", false, true)]
    [InlineData("team", true, true)]
    [InlineData("branch", true, true)]
    [InlineData("bank", true, true)]
    [InlineData("branch", false, false)]
    [InlineData("bank", false, false)]
    [InlineData("sibling", true, false)]
    [InlineData("sibling", false, false)]
    public void OnAUnit_AnOrgUnitPermission_NeedsAnAssignmentWhoseScopeCoversIt(string? scope, bool includeSubUnits, bool held)
    {
        // The tenant, the unit itself, or an ancestor with its sub-units; not an ancestor alone, nor a sibling.
        var assignments = Of(Current([_structure.Name], Path(scope), includeSubUnits));

        Assert.Equal(held, IsHeldOn(assignments, _structure, _team));
    }

    [Fact]
    public void OnAUnit_AScopeBelowIt_DoesntCoverIt()
    {
        var assignments = Of(Current([_structure.Name], _team, includeSubUnits: true));

        Assert.False(IsHeldOn(assignments, _structure, _branch));
    }

    [Fact]
    public void TheScope_OfAnOrgUnitPermission_ListsTheUnitsOfTheAssignmentsInForceThatGiveIt()
    {
        // For SQL (C6): subtrees for path <@ ANY(@subtrees), units alone for path = ANY(@units). Ended, future and other permissions' assignments count for nothing.
        var assignments = Of(
            Current([_structure.Name], _branch, includeSubUnits: true),
            Current([_structure.Name, _auditRead.Name], _sibling),
            Current([_assignments.Name], _bank, includeSubUnits: true),
            new EffectiveAssignment([_structure.Name], _bank, IncludeSubUnits: true, _now.AddDays(-9), _now.AddDays(-1)),
            new EffectiveAssignment([_structure.Name], ScopePath: null, IncludeSubUnits: false, _now.AddDays(1), To: null));

        var scope = assignments.ScopeOf(_structure, _now);

        Assert.False(scope.IsTenantWide);
        Assert.Equal([_branch], scope.Subtrees);
        Assert.Equal([_sibling], scope.Units);
    }

    [Fact]
    public void TheScope_IsTheWholeTenant_WhenAnAssignmentInForceAtTenantScopeGivesThePermission()
    {
        var assignments = Of(Current([_structure.Name], _branch, includeSubUnits: true), Current([_structure.Name], scopePath: null));

        Assert.Same(PermissionScope.Tenant, assignments.ScopeOf(_structure, _now));
        Assert.True(IsHeldOn(assignments, _structure, _team));
        Assert.True(assignments.ScopeOf(_structure, _now).Covers(OrgUnitResource.TopLevel));
    }

    [Fact]
    public void TheScope_OfATenantOrEveryUserPermission_IsTheWholeTenantOrNowhere()
    {
        var onAUnit = Of(Current([_auditRead.Name], _branch, includeSubUnits: true));
        var atTenantScope = Of(Current([_auditRead.Name], scopePath: null));

        Assert.Same(PermissionScope.None, onAUnit.ScopeOf(_auditRead, _now));
        Assert.Same(PermissionScope.Tenant, atTenantScope.ScopeOf(_auditRead, _now));
        Assert.Same(PermissionScope.Tenant, new EffectiveAssignments([]).ScopeOf(_ownAccount, _now));
        Assert.Same(PermissionScope.None, new EffectiveAssignments([]).ScopeOf(_structure, _now));
    }

    [Theory]
    [InlineData(-10, null, true)]
    [InlineData(-10, 10, true)]
    [InlineData(0, null, true)]
    [InlineData(-10, 0, false)]
    [InlineData(-10, -1, false)]
    [InlineData(1, null, false)]
    [InlineData(1, 10, false)]
    public void AnAssignment_GivesItsPermissions_FromItsStartIncluded_ToItsEndExcluded(int fromDays, int? toDays, bool held)
    {
        var assignment = new EffectiveAssignment(
            [_structure.Name, _auditRead.Name], ScopePath: null, IncludeSubUnits: false, _now.AddDays(fromDays), toDays is { } days ? _now.AddDays(days) : null);
        var assignments = Of(assignment);

        Assert.Equal(held, assignments.Holds(_structure, _now));
        Assert.Equal(held, assignments.Holds(_auditRead, _now));
        Assert.Equal(held, IsHeldOn(assignments, _structure, _team));
    }

    [Fact]
    public void AnAssignment_IsDecidedAgainstTheInstantOfEachCheck()
    {
        // The cache keeps the dates, so one value answers differently as time passes, with no write.
        var assignments = Of(new EffectiveAssignment([_structure.Name], ScopePath: null, IncludeSubUnits: false, _now, _now.AddDays(7)));

        Assert.False(assignments.Holds(_structure, _now.AddTicks(-10)));
        Assert.True(assignments.Holds(_structure, _now));
        Assert.True(assignments.Holds(_structure, _now.AddDays(7).AddTicks(-10)));
        Assert.False(assignments.Holds(_structure, _now.AddDays(7)));
    }

    [Fact]
    public void TenantAdmin_HoldsEveryPermission_EvenOneTheCatalogGainedAfterTheAssignmentsWereRead()
    {
        // Its permissions are null: read from the catalog at each check (ADR-0028), so a permission a deployment adds is held at once.
        var assignments = Of(Current(permissions: null, scopePath: null));
        var added = new PermissionDefinition("documents.publish", "documents", PermissionReach.OrgUnit);

        Assert.True(assignments.Holds(_auditRead, _now));
        Assert.True(assignments.Holds(added, _now));
        Assert.True(IsHeldOn(assignments, added, _sibling));
        Assert.Equal(Catalog().Names, assignments.HeldPermissions(Catalog(), _now));
    }

    [Fact]
    public void APermissionsName_IsComparedExactly()
    {
        var assignments = Of(Current(["Audit.Read", "organization.structure.manage "], scopePath: null));

        Assert.False(assignments.Holds(_auditRead, _now));
        Assert.False(assignments.Holds(_structure, _now));
    }

    [Fact]
    public void HeldPermissions_ListsWhatHoldsGrants_InTheCatalogsOrder()
    {
        // audit.read on a unit gives nothing (ADR-0028); organization.import at Tenant scope does, and so does what every user holds.
        var assignments = Of(
            Current([_structure.Name, _auditRead.Name], _branch, includeSubUnits: true),
            Current(["organization.import"], scopePath: null),
            new EffectiveAssignment([_assignments.Name], ScopePath: null, IncludeSubUnits: false, _now.AddDays(1), To: null),
            new EffectiveAssignment(["audit.verify"], ScopePath: null, IncludeSubUnits: false, _now.AddDays(-9), _now.AddDays(-1)));

        Assert.Equal(
            ["identity.me.manage", "organization.import", "organization.read", "organization.structure.manage", "tenancy.branding.read"],
            assignments.HeldPermissions(Catalog(), _now));
    }

    [Fact]
    public void HeldPermissions_WithoutAssignments_AreTheEveryUserOnes()
    {
        Assert.Equal(["identity.me.manage", "organization.read", "tenancy.branding.read"], new EffectiveAssignments([]).HeldPermissions(Catalog(), _now));
    }

    [Theory]
    [InlineData(-30, null, -10, null, -10, null)]
    [InlineData(-10, null, -30, null, -10, null)]
    [InlineData(-30, 20, -10, null, -10, 20)]
    [InlineData(-30, null, -10, 5, -10, 5)]
    [InlineData(-30, 20, -10, 5, -10, 5)]
    [InlineData(5, 20, -10, 10, 5, 10)]
    public void ThroughAPosition_ARoleCounts_WhileTheRoleAssignmentAndTheHoldingBothRun(
        int validFrom, int? validTo, int holdsFrom, int? holdsTo, int from, int? to)
    {
        var held = EffectiveAssignment.ThroughPosition(
            [_structure.Name], _branch, includeSubUnits: true, Day(validFrom), Day(validTo), Day(holdsFrom), Day(holdsTo));

        Assert.NotNull(held);
        Assert.Equal((Day(from), Day(to)), (held.From, held.To));
        Assert.Equal([_structure.Name], held.Permissions!);
        Assert.Equal(_branch, held.ScopePath);
        Assert.True(held.IncludeSubUnits);
    }

    [Theory]
    [InlineData(-30, -10, -10, null)]
    [InlineData(10, null, -30, 10)]
    [InlineData(10, 20, -30, 5)]
    public void ThroughAPosition_ARoleAssignmentAndAHoldingThatDontOverlap_GiveNothing(int validFrom, int? validTo, int holdsFrom, int? holdsTo)
    {
        Assert.Null(EffectiveAssignment.ThroughPosition(
            [_structure.Name], scopePath: null, includeSubUnits: false, Day(validFrom), Day(validTo), Day(holdsFrom), Day(holdsTo)));
    }

    [Fact]
    public void Explain_GivesThePermission_ExactlyWhereTheResolverSaysItsHeld()
    {
        // C8: the explainer and the checks can't disagree. The endpoint's question without a unit, a resource check's on one.
        // A role with both permissions, Tenant Admin's (null: the catalog's), and one with neither; in force, ended, or not yet started.
        (string? Scope, bool IncludeSubUnits)[] scopes = [(null, false), ("bank", true), ("bank", false), ("branch", true), ("team", false), ("sibling", true)];
        (string Name, IReadOnlyList<string>? Permissions)[] roles = [("both", [_structure.Name, _auditRead.Name]), ("Tenant Admin", null), ("neither", [_assignments.Name])];
        (int From, int? To)[] periods = [(-1, null), (-9, 9), (-9, -1), (-9, 0), (1, null)];
        OrgUnitResource?[] questions = [null, OrgUnitResource.At(_team), OrgUnitResource.At(_branch), OrgUnitResource.At(_sibling), OrgUnitResource.TopLevel];
        foreach (var (scope, includeSubUnits) in scopes)
        {
            foreach (var role in roles)
            {
                foreach (var (from, to) in periods)
                {
                    var assignments = Of(new EffectiveAssignment(role.Permissions, Path(scope), includeSubUnits, Day(from), Day(to)));
                    foreach (var permission in new[] { _structure, _auditRead })
                    {
                        foreach (var on in questions)
                        {
                            var held = on is null || permission.Reach != PermissionReach.OrgUnit
                                ? assignments.Holds(permission, _now)
                                : assignments.ScopeOf(permission, _now).Covers(on);
                            Assert.True(
                                held == assignments.Explain(permission, on, _now).Any(verdict => verdict.NotGiven is null),
                                $"{permission.Name} on {on?.Path ?? "nothing"}, {role.Name} on {scope ?? "the tenant"} from day {from} to {to?.ToString(CultureInfo.InvariantCulture) ?? "no end"}");
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void Explain_ListsTheAssignmentsInForceWhoseRoleHoldsThePermission_WithWhyEachGivesNothingHere()
    {
        var atTenantScope = Current([_auditRead.Name, _structure.Name], scopePath: null);
        var onTheBranch = Current([_auditRead.Name, _structure.Name], _branch, includeSubUnits: true);
        var onTheSibling = Current([_structure.Name], _sibling);
        var tenantAdmin = Current(permissions: null, scopePath: null);
        var assignments = Of(
            atTenantScope,
            onTheBranch,
            onTheSibling,
            tenantAdmin,
            Current([_assignments.Name], scopePath: null),
            new EffectiveAssignment([_structure.Name, _auditRead.Name], ScopePath: null, IncludeSubUnits: false, _now.AddDays(-9), _now.AddDays(-1)),
            new EffectiveAssignment([_structure.Name, _auditRead.Name], ScopePath: null, IncludeSubUnits: false, _now.AddDays(1), To: null));

        // A Tenant permission on a unit gives nothing there (ADR-0028). Ended, future and other permissions' assignments aren't listed.
        Assert.Equal(
            [new AssignmentVerdict(atTenantScope, null), new AssignmentVerdict(onTheBranch, NotGivenReason.TenantScopeRequired), new AssignmentVerdict(tenantAdmin, null)],
            assignments.Explain(_auditRead, OrgUnitResource.At(_team), _now));

        // An OrgUnit permission on a unit: a scope that doesn't cover it gives nothing there. Without a unit, any scope gives it.
        Assert.Equal(
            [
                new AssignmentVerdict(atTenantScope, null), new AssignmentVerdict(onTheBranch, null),
                new AssignmentVerdict(onTheSibling, NotGivenReason.OutsideScope), new AssignmentVerdict(tenantAdmin, null),
            ],
            assignments.Explain(_structure, OrgUnitResource.At(_team), _now));
        Assert.All(assignments.Explain(_structure, on: null, _now), verdict => Assert.Null(verdict.NotGiven));

        // The tenant's top level is in no unit's scope: only Tenant scope covers it, as the resource check logs it (C6).
        Assert.Equal(
            [
                new AssignmentVerdict(atTenantScope, null), new AssignmentVerdict(onTheBranch, NotGivenReason.TenantScopeRequired),
                new AssignmentVerdict(onTheSibling, NotGivenReason.TenantScopeRequired), new AssignmentVerdict(tenantAdmin, null),
            ],
            assignments.Explain(_structure, OrgUnitResource.TopLevel, _now));

        // No role holds an EveryUser permission, Tenant Admin's included: it's every active user's (ADR-0028).
        Assert.Empty(assignments.Explain(_ownAccount, on: null, _now));
    }

    private static EffectiveAssignments Of(params EffectiveAssignment[] assignments) => new(assignments);

    // A handler's check on the unit at the path (C6): the permission's scope covers it.
    private static bool IsHeldOn(EffectiveAssignments assignments, PermissionDefinition permission, string unitPath) =>
        assignments.ScopeOf(permission, _now).Covers(OrgUnitResource.At(unitPath));

    private static EffectiveAssignment Current(IReadOnlyList<string>? permissions, string? scopePath, bool includeSubUnits = false) =>
        new(permissions, scopePath, includeSubUnits, _now.AddDays(-1), To: null);

    private static string? Path(string? unit) => unit switch
    {
        null => null,
        "bank" => _bank,
        "branch" => _branch,
        "team" => _team,
        "sibling" => _sibling,
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Not a unit of the test's tree."),
    };

    private static string Label(int n) => new Guid(n, 0, 0, new byte[8]).ToString("N");

    private static DateTimeOffset Day(int days) => _now.AddDays(days);

    private static DateTimeOffset? Day(int? days) => days is { } value ? _now.AddDays(value) : null;

    // Phase 1's names and reaches (§3), in part.
    private static PermissionCatalog Catalog()
    {
        using var provider = new ServiceCollection()
            .AddPermissions(PermissionReach.EveryUser, "tenancy.branding.read", "organization.read", "identity.me.manage")
            .AddPermissions(PermissionReach.Tenant, "audit.read", "audit.verify", "organization.import")
            .AddPermissions(PermissionReach.OrgUnit, "organization.structure.manage", "organization.assignments.manage")
            .BuildServiceProvider();
        return provider.GetRequiredService<PermissionCatalog>();
    }
}
