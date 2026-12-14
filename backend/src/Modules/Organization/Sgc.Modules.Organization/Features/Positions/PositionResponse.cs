using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Features.Positions;

/// <summary>A position as a write returns it.</summary>
/// <param name="Id">The position.</param>
/// <param name="UnitId">The unit it's in.</param>
/// <param name="Code">1 to 32 letters, digits, <c>-</c> or <c>_</c>, as typed; unique among the tenant's active positions whatever the case.</param>
/// <param name="Title">The position's title.</param>
/// <param name="ReportsToId">The position it reports to, in any unit, or <see langword="null"/>.</param>
/// <param name="Status">Whether the position is active or archived.</param>
internal sealed record PositionResponse(PositionId Id, OrgUnitId UnitId, string Code, string Title, PositionId? ReportsToId, PositionStatus Status)
{
    public static PositionResponse From(Position position) =>
        new(position.Id, position.UnitId, position.Code, position.Title, position.ReportsToId, position.Status);
}

/// <summary>The rules of a position's unit, code and title, which creating and changing a position share. <see cref="Position"/> holds the same ones.</summary>
internal static class PositionFields
{
    public static ValidationErrors ValidateDetails(this ValidationErrors errors, OrgUnitId unitId, string? code, string? title) =>
        errors
            .Required(nameof(Position.UnitId), unitId)
            .ValidateCode(nameof(Position.Code), code)
            .ValidateLine(nameof(Position.Title), title, Position.TitleMaxLength);
}
