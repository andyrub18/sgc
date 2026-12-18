using Sgc.Modules.Access.Contracts;
using Sgc.Modules.Access.Contracts.Events;
using Sgc.Modules.Organization.Contracts;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Access.Domain;

/// <summary>
/// Gives a role to a principal, a user or a position, within a scope: the tenant, or an org unit with or without its sub-units (docs/vision.md,
/// ADR-0007), from a start to an optional end, which is excluded. Phase 1 task C4.
/// </summary>
/// <remarks>
/// <para>
/// Only its end changes: later, earlier or removed, while it hasn't ended (<see cref="ChangeEnd"/>), and revoking ends it now (<see cref="Revoke"/>).
/// The row stays, for the history, and keeps its role from being deleted. One that has ended stays ended: the tenant grants a new one.
/// </para>
/// <para>
/// Start and end are instants, in UTC to the microsecond (<see cref="Instant"/>), as Postgres keeps them. The start may be in the past or the future,
/// as an assignment's (B4); a new end is never in the past, so rights are never withdrawn retroactively (owner's decision, 2026-12-16).
/// </para>
/// <para>
/// The rules that read stored state get it from the handler, which reads it under the tenant's roles lock (<c>LockRolesAsync</c>), so that two
/// requests sent together can't both pass them: the overlapping grants, and whether this is the last Tenant Admin assignment that counts (ADR-0028).
/// The principal's and the unit's existence and status come from the Identity and Organization modules.
/// </para>
/// </remarks>
internal sealed class RoleAssignment : AggregateRoot, ITenantOwned
{
    // For EF Core.
    private RoleAssignment()
    {
    }

    public RoleAssignmentId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The role it gives.</summary>
    public RoleId RoleId { get; private set; }

    /// <summary>Whether it gives the role to a user or to a position.</summary>
    public PrincipalType PrincipalType { get; private set; }

    /// <summary>The user's id or the position's, as <see cref="PrincipalType"/> says: of the Identity or the Organization module.</summary>
    public Guid PrincipalId { get; private set; }

    /// <summary>The org unit it gives the role on, or <see langword="null"/> at Tenant scope.</summary>
    public OrgUnitId? UnitId { get; private set; }

    /// <summary>Whether it gives the role on the unit's sub-units too. Always <see langword="false"/> at Tenant scope.</summary>
    public bool IncludeSubUnits { get; private set; }

    /// <summary>When it starts giving the role.</summary>
    public DateTimeOffset ValidFrom { get; private set; }

    /// <summary>When it stops, excluded: never before <see cref="ValidFrom"/>. <see langword="null"/> when it has no end.</summary>
    public DateTimeOffset? ValidTo { get; private set; }

    /// <summary>Whether it was revoked before it started, so that it ends at its start: it never gives the role.</summary>
    public bool IsWithdrawn => ValidTo == ValidFrom;

    /// <summary>An instant as a role assignment keeps it: in UTC, cut to the microsecond, as Postgres keeps it.</summary>
    public static DateTimeOffset Instant(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTimeOffset(utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMicrosecond)), TimeSpan.Zero);
    }

    /// <summary>Gives <paramref name="role"/> to a principal within a scope, and raises <see cref="RoleAssignmentGranted"/>.</summary>
    /// <param name="role">The role to give.</param>
    /// <param name="principal">The user or the position, which exists in the tenant, with its name, which the event names.</param>
    /// <param name="principalInactive">Whether the user is deactivated, or the position archived.</param>
    /// <param name="unit">The org unit to give it on, which exists in the tenant, or <see langword="null"/> for Tenant scope.</param>
    /// <param name="unitArchived">Whether the unit is archived. Ignored at Tenant scope.</param>
    /// <param name="includeSubUnits">Whether it gives the role on the unit's sub-units too.</param>
    /// <param name="validFrom">When it starts, or <see langword="null"/> for <paramref name="now"/>.</param>
    /// <param name="validTo">When it stops, excluded, or <see langword="null"/> for no end.</param>
    /// <param name="sameGrants">
    /// The assignments that give the same role to the same principal on the same scope, which an overlapping one refuses.
    /// Any of them may be in it: only those that overlap count.
    /// </param>
    /// <param name="grantedBy">The user who gives it, or <see langword="null"/> when SGC itself does.</param>
    /// <param name="now">When it's given.</param>
    /// <exception cref="ArgumentException">
    /// Sub-units without a unit, which a request validator refuses, or <paramref name="sameGrants"/> has an assignment of another role, principal or scope.
    /// </exception>
    public static Result<RoleAssignment> Grant(
        Role role,
        PrincipalReference principal,
        bool principalInactive,
        OrgUnitReference? unit,
        bool unitArchived,
        bool includeSubUnits,
        DateTimeOffset? validFrom,
        DateTimeOffset? validTo,
        IReadOnlyCollection<RoleAssignment> sameGrants,
        UserId? grantedBy,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(sameGrants);
        if (includeSubUnits && unit is null)
        {
            throw new ArgumentException("A role assignment at Tenant scope covers everything: it has no sub-units to include.", nameof(includeSubUnits));
        }

        if (sameGrants.FirstOrDefault(other =>
                other.RoleId != role.Id || other.PrincipalId != principal.Id || other.PrincipalType != principal.Type
                || other.UnitId != unit?.Id || other.IncludeSubUnits != includeSubUnits) is { } wrong)
        {
            throw new ArgumentException($"{wrong.Id} gives another role, to another principal or on another scope.", nameof(sameGrants));
        }

        if (role.IsBuiltIn && unit is not null)
        {
            return AccessErrors.RoleAssignmentTenantScopeOnly;
        }

        if (principalInactive)
        {
            return principal.Type == PrincipalType.User ? AccessErrors.RoleAssignmentUserDeactivated : AccessErrors.RoleAssignmentPositionArchived;
        }

        if (unit is not null && unitArchived)
        {
            return AccessErrors.RoleAssignmentUnitArchived;
        }

        var start = Instant(validFrom ?? now);
        var end = validTo is { } given ? Instant(given) : (DateTimeOffset?)null;
        if (CheckEnd(end, start, now).Error is { } endError)
        {
            return endError;
        }

        if (sameGrants.Any(other => other.Overlaps(start, end)))
        {
            return AccessErrors.RoleAssignmentAlreadyAssigned;
        }

        var assignment = new RoleAssignment
        {
            Id = RoleAssignmentId.New(),
            RoleId = role.Id,
            PrincipalType = principal.Type,
            PrincipalId = principal.Id,
            UnitId = unit?.Id,
            IncludeSubUnits = includeSubUnits,
            ValidFrom = start,
            ValidTo = end,
        };
        assignment.Raise(new RoleAssignmentGranted(assignment.Id, assignment.Details(role, principal, unit), end, grantedBy, now));
        return assignment;
    }

    /// <summary>
    /// Gives the assignment a new end, later or earlier, or none, and raises <see cref="RoleAssignmentChanged"/> with its end before and after.
    /// One that has ended stays ended. An end equal to the current one changes nothing and raises nothing. A later end, or none, mustn't make it
    /// overlap another grant of the same role, principal and scope, as <see cref="Grant"/> refuses.
    /// </summary>
    /// <param name="role">Its role, which the event names.</param>
    /// <param name="principal">Its principal, with its name, which the event names.</param>
    /// <param name="unit">Its unit, which the event names, or <see langword="null"/> at Tenant scope.</param>
    /// <param name="validTo">The new end, excluded, or <see langword="null"/> for no end.</param>
    /// <param name="sameGrants">
    /// The assignments that give the same role to the same principal on the same scope; this one may be among them. Only others that overlap count.
    /// </param>
    /// <param name="isLastAdmin">Whether it's the tenant's last Tenant Admin assignment that counts for last-admin protection: it can't get an end.</param>
    /// <param name="changedBy">The user who changes it.</param>
    /// <param name="now">When they change it.</param>
    /// <exception cref="ArgumentException">
    /// The role, the principal or the unit isn't the assignment's, or <paramref name="sameGrants"/> has an assignment of another role, principal or scope.
    /// </exception>
    public Result ChangeEnd(
        Role role,
        PrincipalReference principal,
        OrgUnitReference? unit,
        DateTimeOffset? validTo,
        IReadOnlyCollection<RoleAssignment> sameGrants,
        bool isLastAdmin,
        UserId changedBy,
        DateTimeOffset now)
    {
        var details = Details(role, principal, unit);
        ArgumentNullException.ThrowIfNull(sameGrants);
        if (sameGrants.FirstOrDefault(other =>
                other.RoleId != RoleId || other.PrincipalId != PrincipalId || other.PrincipalType != PrincipalType
                || other.UnitId != UnitId || other.IncludeSubUnits != IncludeSubUnits) is { } wrong)
        {
            throw new ArgumentException($"{wrong.Id} gives another role, to another principal or on another scope.", nameof(sameGrants));
        }

        if (HasEndedAt(now))
        {
            return AccessErrors.RoleAssignmentEnded;
        }

        var end = validTo is { } given ? Instant(given) : (DateTimeOffset?)null;
        if (end == ValidTo)
        {
            return Result.Success();
        }

        if (CheckEnd(end, ValidFrom, now).Error is { } endError)
        {
            return endError;
        }

        if (sameGrants.Any(other => other.Id != Id && other.Overlaps(ValidFrom, end)))
        {
            return AccessErrors.RoleAssignmentAlreadyAssigned;
        }

        if (isLastAdmin && end is not null)
        {
            return AccessErrors.RoleAssignmentLastAdmin;
        }

        var before = ValidTo;
        ValidTo = end;
        Raise(new RoleAssignmentChanged(Id, details, before, end, changedBy, now));
        return Result.Success();
    }

    /// <summary>
    /// Ends the assignment now, and raises <see cref="RoleAssignmentRevoked"/>. One that hasn't started yet ends at its start, so it never gives the role.
    /// The row stays, for the history.
    /// </summary>
    /// <param name="role">Its role, which the event names.</param>
    /// <param name="principal">Its principal, with its name, which the event names.</param>
    /// <param name="unit">Its unit, which the event names, or <see langword="null"/> at Tenant scope.</param>
    /// <param name="isLastAdmin">Whether it's the tenant's last Tenant Admin assignment that counts for last-admin protection: it can't be revoked.</param>
    /// <param name="revokedBy">The user who revokes it.</param>
    /// <param name="now">When they revoke it.</param>
    /// <exception cref="ArgumentException">The role, the principal or the unit isn't the assignment's.</exception>
    public Result Revoke(Role role, PrincipalReference principal, OrgUnitReference? unit, bool isLastAdmin, UserId revokedBy, DateTimeOffset now)
    {
        var details = Details(role, principal, unit);
        if (HasEndedAt(now))
        {
            return AccessErrors.RoleAssignmentEnded;
        }

        if (isLastAdmin)
        {
            return AccessErrors.RoleAssignmentLastAdmin;
        }

        var before = ValidTo;
        var end = Instant(now);
        ValidTo = end < ValidFrom ? ValidFrom : end;
        Raise(new RoleAssignmentRevoked(Id, details, before, ValidTo.Value, revokedBy, now));
        return Result.Success();
    }

    /// <summary>
    /// Whether it counts for last-admin protection (ADR-0028) at <paramref name="now"/>: it gives Tenant Admin, directly to a user whose status is
    /// Active, has started, and has no end (owner's decision, 2026-12-16). Tenant Admin is assigned at Tenant scope only. Assignments to positions
    /// don't count: a position can become empty without the Access module's say, and a user deactivated or still invited can't administer.
    /// </summary>
    /// <param name="role">Its role.</param>
    /// <param name="userActive">Whether its principal is a user whose status is Active. Ignored for a position.</param>
    /// <param name="now">The instant.</param>
    /// <exception cref="ArgumentException"><paramref name="role"/> isn't the assignment's.</exception>
    public bool CountsAsAdminAt(Role role, bool userActive, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(role);
        if (role.Id != RoleId)
        {
            throw new ArgumentException($"{role.Id} isn't the role of {Id}.", nameof(role));
        }

        return role.IsBuiltIn && PrincipalType == PrincipalType.User && userActive && ValidTo is null && ValidFrom <= now;
    }

    /// <summary>
    /// Where an assignment from <paramref name="validFrom"/> to <paramref name="validTo"/>, excluded, stands at <paramref name="now"/>.
    /// Static, so that a read computes it from the two dates it projects, without loading the assignment.
    /// </summary>
    public static RoleAssignmentState StateAt(DateTimeOffset validFrom, DateTimeOffset? validTo, DateTimeOffset now) =>
        validTo == validFrom ? RoleAssignmentState.Withdrawn
        : validTo <= now ? RoleAssignmentState.Past
        : validFrom <= now ? RoleAssignmentState.Current
        : RoleAssignmentState.Future;

    /// <summary>Whether it gives the role at some instant from <paramref name="start"/> to <paramref name="end"/>, excluded, or with no end.</summary>
    public bool Overlaps(DateTimeOffset start, DateTimeOffset? end) =>
        !IsWithdrawn && (end is null || ValidFrom < end) && (ValidTo is null || start < ValidTo);

    /// <summary>What it gives, to whom, where and from when, as its audit facts carry it.</summary>
    /// <exception cref="ArgumentException">The role, the principal or the unit isn't the assignment's.</exception>
    public RoleAssignmentDetails Details(Role role, PrincipalReference principal, OrgUnitReference? unit)
    {
        ArgumentNullException.ThrowIfNull(role);
        ArgumentNullException.ThrowIfNull(principal);
        if (role.Id != RoleId)
        {
            throw new ArgumentException($"{role.Id} isn't the role of {Id}.", nameof(role));
        }

        if (principal.Type != PrincipalType || principal.Id != PrincipalId)
        {
            throw new ArgumentException($"{principal.Type} {principal.Id} isn't the principal of {Id}.", nameof(principal));
        }

        if (unit?.Id != UnitId)
        {
            throw new ArgumentException($"{unit?.Id.ToString() ?? "The tenant"} isn't the scope of {Id}.", nameof(unit));
        }

        return new RoleAssignmentDetails(new RoleReference(role.Id, role.Name), principal, unit, IncludeSubUnits, ValidFrom);
    }

    // Ended or withdrawn: its end has come.
    private bool HasEndedAt(DateTimeOffset now) => IsWithdrawn || ValidTo <= now;

    // An end, when there is one, comes after the start and isn't in the past.
    private static Result CheckEnd(DateTimeOffset? end, DateTimeOffset start, DateTimeOffset now) =>
        end <= start ? AccessErrors.RoleAssignmentEndNotAfterStart
        : end < Instant(now) ? AccessErrors.RoleAssignmentEndInPast
        : Result.Success();
}

/// <summary>Where a role assignment stands at an instant (<see cref="RoleAssignment.StateAt"/>). Computed, never stored.</summary>
internal enum RoleAssignmentState
{
    /// <summary>It starts later.</summary>
    Future,

    /// <summary>It has started and hasn't ended: it gives the role.</summary>
    Current,

    /// <summary>It has ended, or was revoked after it started.</summary>
    Past,

    /// <summary>It was revoked before it started: it never gave the role.</summary>
    Withdrawn,
}
