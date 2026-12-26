using Microsoft.AspNetCore.Mvc;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>Which users of the tenant to read: every filter given narrows them.</summary>
/// <param name="PageSize">How many users a page holds, from 1 to 100: 50 when it isn't given.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>, to read the page after it; the first page without it. Opaque to clients.</param>
/// <param name="Status">Only users with one of these statuses, <c>invited</c>, <c>active</c> or <c>deactivated</c>: repeat it for each. All of them without it.</param>
/// <param name="Search">
/// Only users whose name or address holds each word of this text, in any order, whatever the case and the accents: 1 to 100 characters on one line,
/// trimmed, and at most 10 words.
/// </param>
/// <param name="InvitationSent">
/// Only the invited users whose invitation's email has left, with <c>true</c>, or hasn't as far as SGC knows, with <c>false</c> (Phase 1 task D9).
/// Every user without it.
/// </param>
internal sealed record ListUsersRequest(
    [FromQuery(Name = "pageSize")] int? PageSize,
    [FromQuery(Name = "cursor")] string? Cursor,
    [FromQuery(Name = "status")] string[]? Status,
    [FromQuery(Name = "search")] string? Search,
    [FromQuery(Name = "invitationSent")] bool? InvitationSent);

internal sealed class ListUsersRequestValidator : IRequestValidator<ListUsersRequest>
{
    // One of each: more would repeat one.
    private const int MaxStatuses = 3;

    public void Validate(ListUsersRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Range(nameof(request.PageSize), request.PageSize ?? ListUsers.DefaultPageSize, 1, ListUsers.MaxPageSize);

        // Opaque to clients, so whatever is wrong with it, it has the wrong format.
        if (request.Cursor is { } cursor && !ListUsers.TryParseCursor(cursor, out _, out _))
        {
            errors.Add(nameof(request.Cursor), ValidationCodes.Format);
        }

        if (request.Status is { } statuses)
        {
            if (statuses.Length > MaxStatuses)
            {
                errors.Add(nameof(request.Status), ValidationCodes.Range);
            }

            for (var i = 0; i < statuses.Length && !errors.Has(nameof(request.Status)); i++)
            {
                if (!ListUsers.TryParseStatus(statuses[i], out _))
                {
                    errors.Add($"{nameof(request.Status)}[{i}]", ValidationCodes.Format);
                }
            }
        }

        UserSearch.Validate(errors, nameof(request.Search), request.Search, minLength: 1);
    }
}
