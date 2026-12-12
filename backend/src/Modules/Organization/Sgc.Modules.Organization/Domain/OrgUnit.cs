using System.Text.RegularExpressions;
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
internal sealed partial class OrgUnit : AggregateRoot, ITenantOwned
{
    public const int CodeMaxLength = 32;

    public const int NameMaxLength = 150;

    public const int TypeMaxLength = 50;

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
    /// The unit gets its new <see cref="Path"/>; its descendants' paths are Infrastructure's to rewrite, in the same transaction.
    /// A move under the current parent changes nothing and raises nothing.
    /// </summary>
    /// <param name="newParent">The unit to move it under, or <see langword="null"/> to make it a top-level unit.</param>
    /// <param name="currentParent">The unit's current parent, which the event names, or <see langword="null"/> for a top-level unit.</param>
    /// <param name="movedBy">The user who moves it.</param>
    /// <param name="movedAt">When they move it.</param>
    /// <exception cref="ArgumentException"><paramref name="currentParent"/> isn't the unit's parent.</exception>
    public Result MoveUnder(OrgUnit? newParent, OrgUnit? currentParent, UserId movedBy, DateTimeOffset movedAt)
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

        ParentId = newParent?.Id;
        Path = newParent is null ? OrgUnitPath.Root(Id) : newParent.Path.Child(Id);
        Raise(new OrgUnitMoved(Id, Name, currentParent?.Reference(), newParent?.Reference(), movedBy, movedAt));
        return Result.Success();
    }

    /// <summary>Archives the unit and raises <see cref="OrgUnitArchived"/>. Its code is free again; the unit itself stays.</summary>
    /// <param name="hasActiveSubUnit">Whether an active unit has this one as its parent.</param>
    /// <param name="archivedBy">The user who archives it.</param>
    /// <param name="archivedAt">When they archive it.</param>
    public Result Archive(bool hasActiveSubUnit, UserId archivedBy, DateTimeOffset archivedAt)
    {
        if (Status == OrgUnitStatus.Archived)
        {
            return OrganizationErrors.UnitArchived;
        }

        if (hasActiveSubUnit)
        {
            return OrganizationErrors.UnitNotEmpty;
        }

        Status = OrgUnitStatus.Archived;
        Raise(new OrgUnitArchived(Id, Code, Name, archivedBy, archivedAt));
        return Result.Success();
    }

    /// <summary>The unit as an event names it, with its code and name now.</summary>
    public OrgUnitReference Reference() => new(Id, Code, Name);

    /// <summary>Whether <paramref name="code"/> is 1 to 32 letters, digits, <c>-</c> or <c>_</c>. Letters are ASCII, so comparing codes without case is exact.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodeFormat().IsMatch(code);

    /// <summary>
    /// Whether <paramref name="text"/> has a control character (Unicode category Cc: NUL, tab, line breaks…).
    /// A name or a type is one line of text, and Postgres can't store a NUL.
    /// </summary>
    public static bool HasControlCharacter(string text) => text.Any(char.IsControl);

    private static OrgUnitDetails ValidDetails(string code, string name, string type)
    {
        if (!IsValidCode(code))
        {
            throw new ArgumentException($"'{code}' isn't a code: use 1 to {CodeMaxLength} letters, digits, '-' or '_'.", nameof(code));
        }

        return new OrgUnitDetails(code, ValidLine(name, NameMaxLength, nameof(name)), ValidLine(type, TypeMaxLength, nameof(type)));
    }

    private static string ValidLine(string text, int maxLength, string parameter)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);

        var trimmed = text.Trim();
        if (trimmed.Length is 0 || trimmed.Length > maxLength || HasControlCharacter(trimmed))
        {
            throw new ArgumentException($"A {parameter} has 1 to {maxLength} characters on one line, not counting spaces around it.", parameter);
        }

        return trimmed;
    }

    // \z, not $: $ also matches before a final line break, so "DG\n" would pass.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,32}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodeFormat();
}
