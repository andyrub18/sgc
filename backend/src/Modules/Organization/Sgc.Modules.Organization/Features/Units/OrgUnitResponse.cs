using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Features.Units;

/// <summary>An org unit as a write returns it. Its path stays inside: clients know a unit by its id and its parent.</summary>
/// <param name="Id">The unit.</param>
/// <param name="ParentId">The unit directly above, or <see langword="null"/> for a top-level unit.</param>
/// <param name="Code">1 to 32 letters, digits, <c>-</c> or <c>_</c>, as typed; unique among the tenant's active units whatever the case.</param>
/// <param name="Name">The unit's name.</param>
/// <param name="Type">The unit's type, a label the tenant writes.</param>
/// <param name="Status">Whether the unit is active or archived.</param>
/// <param name="HeadPositionId">The unit's head, one of its own positions, or <see langword="null"/> (B3).</param>
internal sealed record OrgUnitResponse(
    OrgUnitId Id, OrgUnitId? ParentId, string Code, string Name, string Type, OrgUnitStatus Status, PositionId? HeadPositionId)
{
    public static OrgUnitResponse From(OrgUnit unit) =>
        new(unit.Id, unit.ParentId, unit.Code, unit.Name, unit.Type, unit.Status, unit.HeadPositionId);
}

/// <summary>The rules of a unit's code, name and type, which creating and changing a unit share. <see cref="OrgUnit"/> holds the same ones.</summary>
internal static class OrgUnitFields
{
    public static ValidationErrors ValidateDetails(this ValidationErrors errors, string? code, string? name, string? type) =>
        errors
            .ValidateCode(nameof(OrgUnit.Code), code)
            .ValidateLine(nameof(OrgUnit.Name), name, OrgUnit.NameMaxLength)
            .ValidateLine(nameof(OrgUnit.Type), type, OrgUnit.TypeMaxLength);
}
