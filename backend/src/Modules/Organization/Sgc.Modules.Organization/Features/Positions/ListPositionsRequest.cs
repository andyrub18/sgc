using Microsoft.AspNetCore.Mvc;
using Sgc.Modules.Organization.Contracts;
using Sgc.Modules.Organization.Domain;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Organization.Features.Positions;

/// <summary>Which positions of the tenant to read: every filter given narrows them.</summary>
/// <param name="PageSize">How many positions a page holds, from 1 to 100: 50 when it isn't given.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>, to read the page after it; the first page without it. Opaque to clients.</param>
/// <param name="UnitId">Only the positions of this unit. Another tenant's unit, or one that doesn't exist, has none.</param>
/// <param name="IncludeSubUnits">With <paramref name="UnitId"/>, its sub-units' positions too, at any depth.</param>
/// <param name="Vacant"><see langword="true"/>: only active positions without a current holder; <see langword="false"/>: only those with one.</param>
/// <param name="Search">
/// Only positions whose title or code holds this text, whatever the case and the accents: 1 to 100 characters on one line, trimmed.
/// </param>
/// <param name="IncludeArchived">Whether archived positions are read too: left out when not <see langword="true"/>.</param>
internal sealed record ListPositionsRequest(
    [FromQuery(Name = "pageSize")] int? PageSize,
    [FromQuery(Name = "cursor")] string? Cursor,
    [FromQuery(Name = "unitId")] OrgUnitId? UnitId,
    [FromQuery(Name = "includeSubUnits")] bool? IncludeSubUnits,
    [FromQuery(Name = "vacant")] bool? Vacant,
    [FromQuery(Name = "search")] string? Search,
    [FromQuery(Name = "includeArchived")] bool? IncludeArchived);

internal sealed class ListPositionsRequestValidator : IRequestValidator<ListPositionsRequest>
{
    public void Validate(ListPositionsRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Range(nameof(request.PageSize), request.PageSize ?? ListPositions.DefaultPageSize, 1, ListPositions.MaxPageSize);

        // Opaque to clients, so whatever is wrong with it, it has the wrong format.
        if (request.Cursor is { } cursor && !ListPositions.TryParseCursor(cursor, out _, out _))
        {
            errors.Add(nameof(request.Cursor), ValidationCodes.Format);
        }

        // Sub-units of no unit mean nothing.
        if (request.IncludeSubUnits == true)
        {
            errors.Required(nameof(request.UnitId), request.UnitId);
        }

        // One line of text, as the titles it searches: Postgres refuses a NUL in a parameter.
        var search = request.Search?.Trim();
        errors.Length(nameof(request.Search), search, 1, ListPositions.SearchMaxLength);
        if (search is not null && OrgTextRules.HasControlCharacter(search))
        {
            errors.Add(nameof(request.Search), ValidationCodes.Format);
        }
    }
}
