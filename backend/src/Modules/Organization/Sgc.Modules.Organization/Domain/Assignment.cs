using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// A user holding a position (docs/vision.md), primary or acting, from a start to an optional end, which is excluded. Phase 1 task B4.
/// A position may have several holders. A user has at most one primary assignment at a time, any number of acting ones,
/// and holds a position once at a time (owner's decision, 2026-12-14).
/// </summary>
/// <remarks>
/// <para>
/// Start and end are instants, in UTC to the microsecond (<see cref="Instant"/>), as Postgres keeps them. Either may be in the past
/// or the future (owner's decision, 2026-12-14): the audit log keeps when each change was made, and rights are never retroactive.
/// An assignment ended at its start never gave the position: ending one that hasn't started yet withdraws it that way.
/// </para>
/// <para>
/// A rule that reads other assignments gets them from the handler, which reads them under the tenant's structure lock (<c>OrgStructure.LockAsync</c>),
/// so that two requests sent together can't both pass it. The user's existence and status come from the Identity module.
/// </para>
/// </remarks>
internal sealed class Assignment : AggregateRoot, ITenantOwned
{
    // For EF Core.
    private Assignment()
    {
    }

    public AssignmentId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The position the user holds.</summary>
    public PositionId PositionId { get; private set; }

    /// <summary>The user, of the Identity module.</summary>
    public UserId UserId { get; private set; }

    public AssignmentKind Kind { get; private set; }

    /// <summary>When the user starts holding the position.</summary>
    public DateTimeOffset StartsAt { get; private set; }

    /// <summary>When they stop, excluded: never before <see cref="StartsAt"/>. <see langword="null"/> when the assignment has no end.</summary>
    public DateTimeOffset? EndsAt { get; private set; }

    /// <summary>Whether it was ended at its start, before it began: it never gives the position.</summary>
    public bool IsWithdrawn => EndsAt == StartsAt;

    /// <summary>An instant as an assignment keeps it: in UTC, cut to the microsecond, as Postgres keeps it.</summary>
    public static DateTimeOffset Instant(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTimeOffset(utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMicrosecond)), TimeSpan.Zero);
    }

    /// <summary>
    /// Gives <paramref name="position"/> to a user, and raises <see cref="AssignmentStarted"/>. A primary assignment that would overlap
    /// another of the user's is refused, unless <paramref name="replacePrimary"/>: the user's primary assignment that has started by then
    /// ends at the new one's start, which raises <see cref="AssignmentEnded"/>. One that has already ended isn't replaced: its end stays,
    /// as <see cref="End"/> leaves it (owner's decision, 2026-12-15).
    /// </summary>
    /// <param name="position">The position to give.</param>
    /// <param name="unit">The position's unit, which the event names.</param>
    /// <param name="user">The user, who exists in the tenant.</param>
    /// <param name="userName">The user's name, which the events name.</param>
    /// <param name="userDeactivated">Whether the user is deactivated.</param>
    /// <param name="kind">Primary or acting.</param>
    /// <param name="startsAt">When the user starts holding it, or <see langword="null"/> for <paramref name="now"/>.</param>
    /// <param name="endsAt">When they stop, excluded, or <see langword="null"/> for no end.</param>
    /// <param name="replacePrimary">For a primary assignment, whether it replaces the user's current one. Ignored for an acting one.</param>
    /// <param name="held">
    /// The user's other assignments that may overlap this one, each with its position and unit, which an event names if this one replaces it.
    /// Any of the user's assignments may be in it: only those that overlap count.
    /// </param>
    /// <param name="startedBy">The user who gives the position.</param>
    /// <param name="now">When they give it.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="unit"/> isn't the position's, <paramref name="userName"/> is empty, or <paramref name="held"/> has another user's assignment,
    /// or one with another position or unit than its own.
    /// </exception>
    public static Result<Assignment> Start(
        Position position,
        OrgUnit unit,
        UserId user,
        string userName,
        bool userDeactivated,
        AssignmentKind kind,
        DateTimeOffset? startsAt,
        DateTimeOffset? endsAt,
        bool replacePrimary,
        IReadOnlyCollection<HeldPosition> held,
        UserId startedBy,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        ArgumentNullException.ThrowIfNull(held);
        if (unit.Id != position.UnitId)
        {
            throw new ArgumentException($"{unit.Id} isn't the unit of {position.Id}.", nameof(unit));
        }

        if (held.FirstOrDefault(other =>
                other.Assignment.UserId != user || other.Position.Id != other.Assignment.PositionId || other.Unit.Id != other.Position.UnitId) is { } wrong)
        {
            throw new ArgumentException($"{wrong.Assignment.Id} isn't an assignment of {user} with its position and unit.", nameof(held));
        }

        if (position.Status == PositionStatus.Archived)
        {
            return OrganizationErrors.PositionArchived;
        }

        if (userDeactivated)
        {
            return OrganizationErrors.AssignmentUserDeactivated;
        }

        var start = Instant(startsAt ?? now);
        var end = endsAt is { } given ? Instant(given) : (DateTimeOffset?)null;
        if (end <= start)
        {
            return OrganizationErrors.EndNotAfterStart;
        }

        var overlapping = held.Where(other => other.Assignment.Overlaps(start, end)).ToList();
        List<HeldPosition> replaced = [];
        if (kind == AssignmentKind.Primary)
        {
            replaced = [.. OverlappingPrimaries(overlapping, start, end)];

            // Only a primary assignment that started before this one, and hasn't ended by now, can end at its start:
            // ending an ended assignment again is refused by hand too (End), so a backdated start never rewrites a past end.
            if (replaced.Count > 0
                && (!replacePrimary || replaced.Any(other => other.Assignment.StartsAt >= start || other.Assignment.EndsAt <= now)))
            {
                return OrganizationErrors.PrimaryExists;
            }
        }

        if (overlapping.Except(replaced).Any(other => other.Assignment.PositionId == position.Id))
        {
            return OrganizationErrors.AlreadyHolder;
        }

        var assignment = new Assignment
        {
            Id = AssignmentId.New(),
            PositionId = position.Id,
            UserId = user,
            Kind = kind,
            StartsAt = start,
            EndsAt = end,
        };
        foreach (var other in replaced)
        {
            other.Assignment.EndAt(start, other.Position, other.Unit, userName, assignment.Id, startedBy, now);
        }

        assignment.Raise(new AssignmentStarted(
            assignment.Id, position.Reference(), unit.Reference(), user, userName, kind, start, end, startedBy, now));
        return assignment;
    }

    /// <summary>
    /// Ends the assignment at <paramref name="endsAt"/>, or now, and raises <see cref="AssignmentEnded"/> with its end before and after.
    /// Ending only brings the end closer. An assignment that hasn't started yet, ended at or before its start, is withdrawn:
    /// it ends at its start, and never gives the position. An end equal to the current one changes nothing and raises nothing.
    /// </summary>
    /// <param name="position">The assignment's position, which the event names.</param>
    /// <param name="unit">The position's unit, which the event names.</param>
    /// <param name="userName">The user's name, which the event names.</param>
    /// <param name="endsAt">The end, excluded, or <see langword="null"/> for <paramref name="now"/>.</param>
    /// <param name="endedBy">The user who ends it.</param>
    /// <param name="now">When they end it.</param>
    /// <exception cref="ArgumentException"><paramref name="position"/> or <paramref name="unit"/> isn't the assignment's, or <paramref name="userName"/> is empty.</exception>
    public Result End(Position position, OrgUnit unit, string userName, DateTimeOffset? endsAt, UserId endedBy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(position);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        if (position.Id != PositionId)
        {
            throw new ArgumentException($"{position.Id} isn't the position of {Id}.", nameof(position));
        }

        if (unit.Id != position.UnitId)
        {
            throw new ArgumentException($"{unit.Id} isn't the unit of {position.Id}.", nameof(unit));
        }

        if (IsWithdrawn || EndsAt <= now)
        {
            return OrganizationErrors.AssignmentEnded;
        }

        var end = Instant(endsAt ?? now);
        if (end <= StartsAt)
        {
            if (StartsAt <= now)
            {
                return OrganizationErrors.EndNotAfterStart;
            }

            end = StartsAt;
        }

        if (end > EndsAt)
        {
            return OrganizationErrors.EndAfterCurrent;
        }

        if (end == EndsAt)
        {
            return Result.Success();
        }

        EndAt(end, position, unit, userName, replacedBy: null, endedBy, now);
        return Result.Success();
    }

    /// <summary>
    /// Where an assignment from <paramref name="startsAt"/> to <paramref name="endsAt"/>, excluded, stands at <paramref name="now"/>.
    /// Static, so that a read computes it from the two dates it projects, without loading the assignment.
    /// </summary>
    public static AssignmentState StateAt(DateTimeOffset startsAt, DateTimeOffset? endsAt, DateTimeOffset now) =>
        endsAt == startsAt ? AssignmentState.Withdrawn
        : endsAt <= now ? AssignmentState.Past
        : startsAt <= now ? AssignmentState.Current
        : AssignmentState.Future;

    /// <summary>
    /// The primary assignments of <paramref name="held"/> that a primary assignment from <paramref name="start"/> to <paramref name="end"/> would overlap:
    /// those <see cref="Start"/> ends with <c>replacePrimary</c>, and refuses to overlap without it. Their positions' units are checked too (Phase 1 task C6).
    /// </summary>
    /// <param name="held">The user's assignments.</param>
    /// <param name="start">The new assignment's start, as <see cref="Instant"/> keeps it.</param>
    /// <param name="end">Its end, excluded, as <see cref="Instant"/> keeps it, or <see langword="null"/>.</param>
    public static IEnumerable<HeldPosition> OverlappingPrimaries(IEnumerable<HeldPosition> held, DateTimeOffset start, DateTimeOffset? end) =>
        held.Where(other => other.Assignment.Kind == AssignmentKind.Primary && other.Assignment.Overlaps(start, end));

    /// <summary>Whether it gives the position at some instant from <paramref name="start"/> to <paramref name="end"/>, excluded, or with no end.</summary>
    public bool Overlaps(DateTimeOffset start, DateTimeOffset? end) =>
        !IsWithdrawn && (end is null || StartsAt < end) && (EndsAt is null || start < EndsAt);

    private void EndAt(
        DateTimeOffset end, Position position, OrgUnit unit, string userName, AssignmentId? replacedBy, UserId endedBy, DateTimeOffset now)
    {
        var before = EndsAt;
        EndsAt = end;
        Raise(new AssignmentEnded(
            Id, position.Reference(), unit.Reference(), UserId, userName, Kind, StartsAt, before, end, replacedBy, endedBy, now));
    }
}

/// <summary>One of a user's assignments, with its position and unit, which an event names if a new primary assignment replaces it.</summary>
/// <param name="Assignment">The assignment.</param>
/// <param name="Position">Its position.</param>
/// <param name="Unit">The position's unit.</param>
internal sealed record HeldPosition(Assignment Assignment, Position Position, OrgUnit Unit);
