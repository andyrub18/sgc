using Microsoft.AspNetCore.Mvc;
using Sgc.Modules.Audit.Domain;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Audit.Features.ListEntries;

/// <summary>Which entries of the tenant's audit log to read: every filter given narrows them.</summary>
/// <param name="PageSize">How many entries a page holds, from 1 to 100: 50 when it isn't given.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>, to read the page after it; the first page without it. Opaque to clients.</param>
/// <param name="Action">Only entries with one of these actions, such as <c>tenancy.branding.changed</c>: repeat it for each, at most 20.</param>
/// <param name="From">Only entries that happened at this instant or after it: ISO 8601 with an offset, such as <c>2026-12-01T00:00:00-05:00</c>.</param>
/// <param name="To">Only entries that happened before this instant, which is excluded: ISO 8601 with an offset, after <paramref name="From"/>.</param>
internal sealed record ListAuditEntriesRequest(
    [FromQuery(Name = "pageSize")] int? PageSize,
    [FromQuery(Name = "cursor")] string? Cursor,
    [FromQuery(Name = "action")] string[]? Action,
    [FromQuery(Name = "from")] string? From,
    [FromQuery(Name = "to")] string? To);

internal sealed class ListAuditEntriesRequestValidator : IRequestValidator<ListAuditEntriesRequest>
{
    public void Validate(ListAuditEntriesRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Range(nameof(request.PageSize), request.PageSize ?? ListAuditEntries.DefaultPageSize, 1, ListAuditEntries.MaxPageSize);

        // Opaque to clients, so whatever is wrong with it, it has the wrong format.
        if (request.Cursor is { } cursor && !ListAuditEntries.TryParseCursor(cursor, out _))
        {
            errors.Add(nameof(request.Cursor), ValidationCodes.Format);
        }

        if (request.Action is { } actions)
        {
            if (actions.Length > ListAuditEntries.MaxActions)
            {
                errors.Add(nameof(request.Action), ValidationCodes.Range);
            }

            for (var i = 0; i < actions.Length && !errors.Has(nameof(request.Action)); i++)
            {
                var field = $"{nameof(request.Action)}[{i}]";
                errors.Required(field, actions[i]).Length(field, actions[i], 1, AuditEntry.ActionMaxLength);
            }
        }

        var from = Instant(nameof(request.From), request.From, errors);
        var to = Instant(nameof(request.To), request.To, errors);
        if (from is not null && to is not null && to <= from)
        {
            errors.Add(nameof(request.To), ValidationCodes.Range);
        }
    }

    private static DateTimeOffset? Instant(string field, string? text, ValidationErrors errors)
    {
        errors.Length(field, text, 1, ListAuditEntries.InstantMaxLength).Matches(field, text, ListAuditEntries.InstantPattern());
        if (text is null || errors.Has(field))
        {
            return null;
        }

        if (!ListAuditEntries.TryParseInstant(text, out var instant))
        {
            errors.Add(field, ValidationCodes.Format);
            return null;
        }

        return instant;
    }
}
