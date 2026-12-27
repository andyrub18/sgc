using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Contracts.Events;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Organization.Domain;

/// <summary>
/// A node of a tenant's org chart (docs/vision.md): a company, division, department, branch or team. A tenant may have several top-level units.
/// Phase 1 task B2.
/// </summary>
/// <remarks>
/// <para>
/// Its code, name and type come from requests that a validator has already checked, so a value that breaks a rule below is a bug and throws.
/// A rule that needs stored state returns an <see cref="Error"/>: the handler reads the state (whether the code is taken, whether the unit
/// has an active sub-unit) under the tenant's structure lock and passes it in, and this class decides.
/// </para>
/// <para>A change or a move that changes nothing raises nothing, so importing the same files twice changes nothing (B7).</para>
/// </remarks>
internal sealed class OrgUnit : AggregateRoot, ITenantOwned
{
    public const int CodeMaxLength = OrgTextRules.CodeMaxLength;

    public const int NameMaxLength = 150;

    public const int TypeMaxLength = 50;

    /// <summary>
    /// How many levels a tenant's tree may have, the top one included (project owner, 2026-12-27). Every unit counts, archived ones too:
    /// a move carries them along. Real org charts are far shallower, and Postgres refuses to index a path of about 55 levels.
    /// The messages of <see cref="OrganizationErrors.TooDeep"/> name it.
    /// </summary>
    public const int MaxDepth = 20;

    // For EF Core.
    private OrgUnit()
    {
    }

    public OrgUnitId Id { get; private set; }

    /// <inheritdoc />
    public TenantId TenantId { get; private set; }

    /// <summary>The unit directly above, or <see langword="null"/> for a top-level unit.</summary>
    public OrgUnitId? ParentId { get; private set; }

    /// <summary>The ids from the top of the tree down to this unit (<see cref="OrgUnitPath"/>).</summary>
    public OrgUnitPath Path { get; private set; } = null!;

    /// <summary>
    /// 1 to 32 letters, digits, <c>-</c> or <c>_</c>, as typed: unique among the tenant's active units whatever the case.
    /// The org chart's files name units by it (B7).
    /// </summary>
    public string Code { get; private set; } = null!;

    /// <summary>The unit's name, 1 to 150 characters on one line, trimmed. Two units may have the same name.</summary>
    public string Name { get; private set; } = null!;

    /// <summary>A short label the tenant writes (Direction, Agence…), 1 to 50 characters on one line, trimmed. Nothing depends on it yet.</summary>
    public string Type { get; private set; } = null!;

    public OrgUnitStatus Status { get; private set; }

    /// <summary>
    /// The unit's head: one of its own active positions, or <see langword="null"/> (task B3). Approval workflows route to it from Phase 3
    /// (ADR-0009's <c>UnitHead</c>); Phase 1 stores and shows it.
    /// </summary>
    public PositionId? HeadPositionId { get; private set; }

    /// <summary>Creates an active unit under <paramref name="parent"/>, or at the top, and raises <see cref="OrgUnitCreated"/>.</summary>
    /// <param name="parent">The unit to create it under, or <see langword="null"/> for a top-level unit.</param>
    /// <param name="code">Its code.</param>
    /// <param name="name">Its name.</param>
    /// <param name="type">Its type.</param>
    /// <param name="codeTaken">Whether another active unit of the tenant has the code, whatever the case.</param>
    /// <param name="createdBy">The user who creates it.</param>
    /// <param name="createdAt">When they create it.</param>
    /// <exception cref="ArgumentException">The code, the name or the type breaks its rule.</exception>
    public static Result<OrgUnit> Create(
        OrgUnit? parent, string code, string name, string type, bool codeTaken, UserId createdBy, DateTimeOffset createdAt)
    {
        var details = ValidDetails(code, name, type);
        if (parent is { Status: OrgUnitStatus.Archived })
        {
            return OrganizationErrors.ParentArchived;
        }

        if (IsTooDeepUnder(parent, levelsBelow: 0))
        {
            return OrganizationErrors.TooDeep;
        }

        if (codeTaken)
        {
            return OrganizationErrors.CodeTaken;
        }

        var id = OrgUnitId.New();
        var unit = new OrgUnit
        {
            Id = id,
            ParentId = parent?.Id,
            Path = parent is null ? OrgUnitPath.Root(id) : parent.Path.Child(id),
            Code = details.Code,
            Name = details.Name,
            Type = details.Type,
            Status = OrgUnitStatus.Active,
        };
        unit.Raise(new OrgUnitCreated(id, parent?.Reference(), unit.Code, unit.Name, unit.Type, createdBy, createdAt));
        return unit;
    }

    /// <summary>
    /// Changes the code, the name and the type, and raises <see cref="OrgUnitChanged"/> with them before and after.
    /// Values equal to the current ones, once trimmed, change nothing and raise nothing. The path stays: it holds ids only.
    /// </summary>
    /// <param name="code">The new code.</param>
    /// <param name="name">The new name.</param>
    /// <param name="type">The new type.</param>
    /// <param name="codeTaken">Whether another active unit of the tenant has the new code, whatever the case.</param>
    /// <param name="changedBy">The user who changes it.</param>
    /// <param name="changedAt">When they change it.</param>
    /// <exception cref="ArgumentException">The code, the name or the type breaks its rule.</exception>
    public Result Change(string code, string name, string type, bool codeTaken, UserId changedBy, DateTimeOffset changedAt)
    {
        var after = ValidDetails(code, name, type);
        if (Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.UnitArchived;
        }

        var before = new OrgUnitDetails(Code, Name, Type);
        if (after == before)
        {
            return Result.Success();
        }

        if (codeTaken)
        {
            return OrganizationErrors.CodeTaken;
        }

        (Code, Name, Type) = (after.Code, after.Name, after.Type);
        Raise(new OrgUnitChanged(Id, before, after, changedBy, changedAt));
        return Result.Success();
    }

    /// <summary>
    /// Moves the unit under <paramref name="newParent"/>, or to the top, and raises <see cref="OrgUnitMoved"/> with the parent before and after.
    /// The unit gets its new <see cref="Path"/>; its descendants' paths are rewritten in the same transaction: by Infrastructure in one statement
    /// (<c>MoveUnit</c>), or by <see cref="FollowParent"/> on each of them (the import, B7).
    /// A move under the current parent changes nothing and raises nothing.
    /// </summary>
    /// <param name="newParent">The unit to move it under, or <see langword="null"/> to make it a top-level unit.</param>
    /// <param name="currentParent">The unit's current parent, which the event names, or <see langword="null"/> for a top-level unit.</param>
    /// <param name="levelsBelow">How many levels of sub-units the unit has under it, archived ones included: 0 without any. They move with it.</param>
    /// <param name="movedBy">The user who moves it.</param>
    /// <param name="movedAt">When they move it.</param>
    /// <exception cref="ArgumentException"><paramref name="currentParent"/> isn't the unit's parent.</exception>
    public Result MoveUnder(OrgUnit? newParent, OrgUnit? currentParent, int levelsBelow, UserId movedBy, DateTimeOffset movedAt)
    {
        if (currentParent?.Id != ParentId)
        {
            throw new ArgumentException($"{currentParent?.Id.ToString() ?? "No unit"} isn't the parent of {Id}.", nameof(currentParent));
        }

        if (Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.UnitArchived;
        }

        if (newParent?.Id == ParentId)
        {
            return Result.Success();
        }

        if (newParent is not null && newParent.Path.IsWithin(Path))
        {
            return OrganizationErrors.MoveIntoOwnSubtree;
        }

        if (newParent is { Status: OrgUnitStatus.Archived })
        {
            return OrganizationErrors.ParentArchived;
        }

        if (IsTooDeepUnder(newParent, levelsBelow))
        {
            return OrganizationErrors.TooDeep;
        }

        ParentId = newParent?.Id;
        Path = newParent is null ? OrgUnitPath.Root(Id) : newParent.Path.Child(Id);
        Raise(new OrgUnitMoved(Id, Name, currentParent?.Reference(), newParent?.Reference(), movedBy, movedAt));
        return Result.Success();
    }

    /// <summary>
    /// Takes the path under <paramref name="parent"/>'s, its parent's, after an ancestor moved: a unit's descendants move with it, as
    /// <c>OrgStructure.MoveSubtreeAsync</c> moves them in one statement, and raise nothing. Archived units follow too. The import (task B7) calls it,
    /// parents before children, since it moves units and creates others under them in memory.
    /// </summary>
    /// <param name="parent">The unit's parent, with its path as it is now, or <see langword="null"/> for a top-level unit.</param>
    /// <returns>Whether the path changed.</returns>
    /// <exception cref="ArgumentException"><paramref name="parent"/> isn't the unit's parent.</exception>
    public bool FollowParent(OrgUnit? parent)
    {
        if (parent?.Id != ParentId)
        {
            throw new ArgumentException($"{parent?.Id.ToString() ?? "No unit"} isn't the parent of {Id}.", nameof(parent));
        }

        var path = parent is null ? OrgUnitPath.Root(Id) : parent.Path.Child(Id);
        if (path == Path)
        {
            return false;
        }

        Path = path;
        return true;
    }

    /// <summary>
    /// Archives the unit and raises <see cref="OrgUnitArchived"/>. Its code is free again; the unit itself stays.
    /// An archived unit has no head: its positions, the head among them, are archived before it.
    /// </summary>
    /// <param name="hasActiveSubUnit">Whether an active unit has this one as its parent.</param>
    /// <param name="hasActivePosition">Whether an active position is in this unit (B3).</param>
    /// <param name="archivedBy">The user who archives it.</param>
    /// <param name="archivedAt">When they archive it.</param>
    public Result Archive(bool hasActiveSubUnit, bool hasActivePosition, UserId archivedBy, DateTimeOffset archivedAt)
    {
        if (Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.UnitArchived;
        }

        if (hasActiveSubUnit)
        {
            return OrganizationErrors.UnitNotEmpty;
        }

        if (hasActivePosition)
        {
            return OrganizationErrors.UnitHasPositions;
        }

        Status = OrgUnitStatus.Archived;
        Raise(new OrgUnitArchived(Id, Code, Name, archivedBy, archivedAt));
        return Result.Success();
    }

    /// <summary>
    /// Makes <paramref name="head"/> the unit's head, or clears the head, and raises <see cref="OrgUnitHeadChanged"/> with the head before and after.
    /// Setting the current head again changes nothing and raises nothing. A position archived or moved to another unit stops being its head:
    /// the handler clears it with this method, in the same transaction.
    /// </summary>
    /// <param name="head">One of the unit's own active positions, or <see langword="null"/> to clear the head.</param>
    /// <param name="currentHead">The current head as the event names it, or <see langword="null"/> when there's none.</param>
    /// <param name="changedBy">The user whose request changes it.</param>
    /// <param name="changedAt">When it changes.</param>
    /// <exception cref="ArgumentException"><paramref name="currentHead"/> isn't the unit's head.</exception>
    public Result SetHead(Position? head, PositionReference? currentHead, UserId changedBy, DateTimeOffset changedAt)
    {
        if (currentHead?.Id != HeadPositionId)
        {
            throw new ArgumentException($"{currentHead?.Id.ToString() ?? "No position"} isn't the head of {Id}.", nameof(currentHead));
        }

        if (Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.UnitArchived;
        }

        if (head?.Id == HeadPositionId)
        {
            return Result.Success();
        }

        if (head is not null && head.UnitId != Id)
        {
            return OrganizationErrors.HeadOutsideUnit;
        }

        if (head is { Status: PositionStatus.Archived })
        {
            return OrganizationErrors.PositionArchived;
        }

        HeadPositionId = head?.Id;
        Raise(new OrgUnitHeadChanged(Id, Name, currentHead, head?.Reference(), changedBy, changedAt));
        return Result.Success();
    }

    /// <summary>The unit as an event names it, with its code and name now.</summary>
    public OrgUnitReference Reference() => new(Id, Code, Name);

    // Whether a unit with that many levels under it would reach past the last level.
    private static bool IsTooDeepUnder(OrgUnit? parent, int levelsBelow) => (parent?.Path.Depth ?? 0) + 1 + levelsBelow > MaxDepth;

    private static OrgUnitDetails ValidDetails(string code, string name, string type) =>
        new(
            OrgTextRules.ValidCode(code, nameof(code)),
            OrgTextRules.ValidLine(name, NameMaxLength, nameof(name)),
            OrgTextRules.ValidLine(type, TypeMaxLength, nameof(type)));
}
