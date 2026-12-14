using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// A seat in an org unit (docs/vision.md), such as "Credit Analyst, Branch Pétion-Ville". Several users may hold it at once (<see cref="Assignment"/>);
/// with no current holder, it's vacant. It may report to a position of any unit. Phase 1 task B3.
/// </summary>
/// <remarks>
/// <para>
/// Its code and title come from requests that a validator has already checked, so a value that breaks a rule is a bug and throws.
/// A rule that needs stored state returns an <see cref="Error"/>: the handler reads the state (whether the code is taken, the chain of positions
/// above the one it would report to, whether a position reports to it) under the tenant's structure lock and passes it in, and this class decides.
/// </para>
/// <para>Nothing reads reporting lines before Phase 3: Phase 1 stores and shows them. A change that changes nothing raises nothing.</para>
/// </remarks>
internal sealed class Position : AggregateRoot, ITenantOwned
{
    public const int CodeMaxLength = OrgTextRules.CodeMaxLength;

    public const int TitleMaxLength = 150;

    // For EF Core.
    private Position()
    {
    }

    public PositionId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The unit the position is in.</summary>
    public OrgUnitId UnitId { get; private set; }

    /// <summary>
    /// 1 to 32 letters, digits, <c>-</c> or <c>_</c>, as typed: unique among the tenant's active positions whatever the case.
    /// The org chart's files name positions by it (B7).
    /// </summary>
    public string Code { get; private set; } = null!;

    /// <summary>The position's title, 1 to 150 characters on one line, trimmed. Two positions may have the same title.</summary>
    public string Title { get; private set; } = null!;

    /// <summary>The position it reports to, in any unit, or <see langword="null"/>. Following these never comes back to the position.</summary>
    public PositionId? ReportsToId { get; private set; }

    public PositionStatus Status { get; private set; }

    /// <summary>Creates an active position in <paramref name="unit"/> and raises <see cref="PositionCreated"/>.</summary>
    /// <param name="unit">The unit to create it in.</param>
    /// <param name="code">Its code.</param>
    /// <param name="title">Its title.</param>
    /// <param name="reportsTo">The position it reports to, or <see langword="null"/>. A new position can't be in a reporting cycle.</param>
    /// <param name="codeTaken">Whether another active position of the tenant has the code, whatever the case.</param>
    /// <param name="createdBy">The user who creates it.</param>
    /// <param name="createdAt">When they create it.</param>
    /// <exception cref="ArgumentException">The code or the title breaks its rule.</exception>
    public static Result<Position> Create(
        OrgUnit unit, string code, string title, Position? reportsTo, bool codeTaken, UserId createdBy, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(unit);

        var validCode = OrgTextRules.ValidCode(code, nameof(code));
        var validTitle = OrgTextRules.ValidLine(title, TitleMaxLength, nameof(title));
        if (unit.Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.PositionUnitArchived;
        }

        if (reportsTo is { Status: PositionStatus.Archived })
        {
            return OrganizationErrors.ReportsToArchived;
        }

        if (codeTaken)
        {
            return OrganizationErrors.PositionCodeTaken;
        }

        var position = new Position
        {
            Id = PositionId.New(),
            UnitId = unit.Id,
            Code = validCode,
            Title = validTitle,
            ReportsToId = reportsTo?.Id,
            Status = PositionStatus.Active,
        };
        position.Raise(new PositionCreated(position.Id, unit.Reference(), validCode, validTitle, reportsTo?.Reference(), createdBy, createdAt));
        return position;
    }

    /// <summary>
    /// Changes the unit, the code, the title and the reporting line, and raises <see cref="PositionChanged"/> with them before and after.
    /// Values equal to the current ones, once trimmed, change nothing and raise nothing. A head moved to another unit stops being its head:
    /// the old unit's head is cleared, which raises <see cref="OrgUnitHeadChanged"/> (owner's decision, 2026-12-14).
    /// </summary>
    /// <param name="currentUnit">The position's unit now, which the event names, and whose head it may be.</param>
    /// <param name="newUnit">The unit to move it to, or <paramref name="currentUnit"/> to keep it there.</param>
    /// <param name="code">The new code.</param>
    /// <param name="title">The new title.</param>
    /// <param name="currentReportsTo">The position it reports to now, which the event names, or <see langword="null"/>.</param>
    /// <param name="newReportsTo">The position it will report to, or <see langword="null"/> for none.</param>
    /// <param name="newReportsToChain">
    /// When the reporting line changes, <paramref name="newReportsTo"/> and every position above it, by following their reporting lines.
    /// Otherwise it isn't read.
    /// </param>
    /// <param name="codeTaken">Whether another active position of the tenant has the new code, whatever the case.</param>
    /// <param name="changedBy">The user who changes it.</param>
    /// <param name="changedAt">When they change it.</param>
    /// <exception cref="ArgumentException">
    /// The code or the title breaks its rule, or <paramref name="currentUnit"/> or <paramref name="currentReportsTo"/> isn't the position's.
    /// </exception>
    public Result Change(
        OrgUnit currentUnit,
        OrgUnit newUnit,
        string code,
        string title,
        Position? currentReportsTo,
        Position? newReportsTo,
        IReadOnlyCollection<PositionId> newReportsToChain,
        bool codeTaken,
        UserId changedBy,
        DateTimeOffset changedAt)
    {
        ArgumentNullException.ThrowIfNull(currentUnit);
        ArgumentNullException.ThrowIfNull(newUnit);
        ArgumentNullException.ThrowIfNull(newReportsToChain);
        if (currentUnit.Id != UnitId)
        {
            throw new ArgumentException($"{currentUnit.Id} isn't the unit of {Id}.", nameof(currentUnit));
        }

        if (currentReportsTo?.Id != ReportsToId)
        {
            throw new ArgumentException($"{currentReportsTo?.Id.ToString() ?? "No position"} isn't the one {Id} reports to.", nameof(currentReportsTo));
        }

        var validCode = OrgTextRules.ValidCode(code, nameof(code));
        var validTitle = OrgTextRules.ValidLine(title, TitleMaxLength, nameof(title));
        if (Status == PositionStatus.Archived)
        {
            return OrganizationErrors.PositionArchived;
        }

        var before = new PositionDetails(currentUnit.Reference(), Code, Title, currentReportsTo?.Reference());
        var after = new PositionDetails(newUnit.Reference(), validCode, validTitle, newReportsTo?.Reference());
        if (after == before)
        {
            return Result.Success();
        }

        // An active position keeps its unit from being archived, so only a move can meet an archived unit.
        if (newUnit.Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.PositionUnitArchived;
        }

        if (newReportsTo is not null && newReportsTo.Id != ReportsToId)
        {
            if (newReportsTo.Id == Id || newReportsToChain.Contains(Id))
            {
                return OrganizationErrors.ReportingCycle;
            }

            if (newReportsTo.Status == PositionStatus.Archived)
            {
                return OrganizationErrors.ReportsToArchived;
            }
        }

        if (codeTaken)
        {
            return OrganizationErrors.PositionCodeTaken;
        }

        if (newUnit.Id != UnitId && currentUnit.HeadPositionId == Id)
        {
            ClearHeadOf(currentUnit, changedBy, changedAt);
        }

        (UnitId, Code, Title, ReportsToId) = (newUnit.Id, validCode, validTitle, newReportsTo?.Id);
        Raise(new PositionChanged(Id, before, after, changedBy, changedAt));
        return Result.Success();
    }

    /// <summary>
    /// Archives a position that nobody holds, now or later, and that no active position reports to, and raises <see cref="PositionArchived"/>.
    /// Its code is free again; the position itself stays.
    /// An archived head stops being its unit's head: the unit's head is cleared, which raises <see cref="OrgUnitHeadChanged"/>.
    /// </summary>
    /// <param name="unit">The position's unit, which the event names, and whose head it may be.</param>
    /// <param name="hasHolder">Whether a user holds the position now or later: an assignment that hasn't ended and wasn't withdrawn (B4).</param>
    /// <param name="hasActiveReport">Whether an active position reports to this one.</param>
    /// <param name="archivedBy">The user who archives it.</param>
    /// <param name="archivedAt">When they archive it.</param>
    /// <exception cref="ArgumentException"><paramref name="unit"/> isn't the position's.</exception>
    public Result Archive(OrgUnit unit, bool hasHolder, bool hasActiveReport, UserId archivedBy, DateTimeOffset archivedAt)
    {
        ArgumentNullException.ThrowIfNull(unit);
        if (unit.Id != UnitId)
        {
            throw new ArgumentException($"{unit.Id} isn't the unit of {Id}.", nameof(unit));
        }

        if (Status == PositionStatus.Archived)
        {
            return OrganizationErrors.PositionArchived;
        }

        if (hasHolder)
        {
            return OrganizationErrors.PositionHasHolders;
        }

        if (hasActiveReport)
        {
            return OrganizationErrors.PositionHasReports;
        }

        if (unit.HeadPositionId == Id)
        {
            ClearHeadOf(unit, archivedBy, archivedAt);
        }

        Status = PositionStatus.Archived;
        Raise(new PositionArchived(Id, unit.Reference(), Code, Title, archivedBy, archivedAt));
        return Result.Success();
    }

    /// <summary>The position as an event names it, with its code and title now.</summary>
    public PositionReference Reference() => new(Id, Code, Title);

    // Clears the head of the unit this active position is the head of, before the position changes, so the fact names it as it was.
    // The unit can't refuse: it holds an active position, this one, so it isn't archived.
    private void ClearHeadOf(OrgUnit unit, UserId changedBy, DateTimeOffset changedAt)
    {
        if (unit.SetHead(null, Reference(), changedBy, changedAt).Error is { } error)
        {
            throw new InvalidOperationException($"{unit.Id} refused to clear its head {Id}: {error.Code}.");
        }
    }
}
