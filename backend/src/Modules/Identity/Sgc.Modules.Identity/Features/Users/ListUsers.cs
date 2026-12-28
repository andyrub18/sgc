using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Organization.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>
/// <c>GET /api/v1/users</c>: the request's tenant's users, by name, a page at a time, each with their status and the positions they hold now
/// (Phase 1 task D6), and an invited one with their invitation (D9). Without a status filter it lists them all, deactivated ones too
/// (owner's decision, 2026-12-26).
/// </summary>
/// <remarks>
/// Keyset paging, as every list of SGC (<c>.claude/rules/backend.md</c>, Lists): sorted by name, then id, and the cursor is the last user's.
/// A user invited or renamed meanwhile never shifts a page: they land before or after the cursor. Every filter is SQL, before the page is cut.
/// One statement reads the page, and one call to Organization the positions.
/// </remarks>
internal static class ListUsers
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 100;

    private const int IdLength = 36;

    public static RouteGroupBuilder MapListUsers(this RouteGroupBuilder users)
    {
        users.MapGet("/", HandleAsync)
            .RequirePermission(IdentityPermissions.ReadUsers)
            .WithName("ListUsers")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return users;
    }

    /// <summary>The cursor after <paramref name="user"/>: their id and their name, which no other user has together.</summary>
    public static string Cursor(UserId user, string displayName) => PageCursor.Encode(user.Value.ToString("D") + displayName);

    /// <summary>
    /// Reads a cursor that <see cref="Cursor"/> wrote. The name comes from the identity provider, so it may hold any character but a NUL, which Postgres
    /// can't store and refuses in a parameter: a forged cursor never reaches it with one.
    /// </summary>
    public static bool TryParseCursor(string cursor, out UserId user, out string displayName)
    {
        (user, displayName) = (default, string.Empty);
        if (!PageCursor.TryDecode(cursor, out var key)
            || key.Length is <= IdLength or > IdLength + User.DisplayNameMaxLength
            || !Guid.TryParseExact(key.AsSpan(0, IdLength), "D", out var id)
            || id == Guid.Empty
            || key.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        (user, displayName) = (UserId.From(id), key[IdLength..]);
        return true;
    }

    /// <summary>A status as JSON writes it, <c>invited</c>, <c>active</c> or <c>deactivated</c>, and nothing else: not a number, not another case.</summary>
    public static bool TryParseStatus(string? text, out UserStatus status)
    {
        (var parsed, status) = text switch
        {
            "invited" => (true, UserStatus.Invited),
            "active" => (true, UserStatus.Active),
            "deactivated" => (true, UserStatus.Deactivated),
            _ => (false, default),
        };
        return parsed;
    }

    private static async Task<Ok<UserPage>> HandleAsync(
        [AsParameters] ListUsersRequest request, IOrganizationQueries organization, TimeProvider clock, IdentityDbContext db, CancellationToken ct)
    {
        // The validator accepted the request, so every value it holds reads.
        var pageSize = request.PageSize ?? DefaultPageSize;

        // The query filter and row-level security keep it to the request's tenant (ADR-0005).
        var users = db.Users.AsNoTracking();
        if (request.Status is { Length: > 0 } texts)
        {
            UserStatus[] statuses = [.. texts.Select(text => TryParseStatus(text, out var status) ? status : default).Distinct()];
            users = users.Where(user => statuses.Contains(user.Status));
        }

        if (request.InvitationSent is { } sent)
        {
            // Of the invited users only: the date of a user who signed in, or who is deactivated, says nothing any more.
            users = users.Where(user => user.Status == UserStatus.Invited && (user.InvitationEmailSentAt != null) == sent);
        }

        if (request.Search is { } search)
        {
            users = users.Matching(UserSearch.Words(search));
        }

        if (request.Cursor is { } cursor)
        {
            // A row comparison, as ORDER BY sorts: (name, id) after the cursor's, in the database's collation.
            _ = TryParseCursor(cursor, out var afterId, out var afterName);
            users = users.Where(user => EF.Functions.GreaterThan(ValueTuple.Create(user.DisplayName, user.Id), ValueTuple.Create(afterName, afterId)));
        }

        // One more than the page, to know whether another page follows.
        var rows = await users
            .OrderBy(user => user.DisplayName)
            .ThenBy(user => user.Id)
            .Select(user => new { user.Id, user.DisplayName, user.Email, user.Status, user.InvitationRequestedAt, user.InvitationEmailSentAt })
            .Take(pageSize + 1)
            .ToListAsync(ct);

        var page = rows.Take(pageSize).ToList();
        var positions = await organization.FindCurrentPositionsAsync([.. page.Select(user => user.Id)], ct);
        var now = clock.GetUtcNow();
        var nextCursor = rows.Count > pageSize ? Cursor(page[^1].Id, page[^1].DisplayName) : null;
        return TypedResults.Ok(new UserPage(
            [.. page.Select(user => new UserListItem(
                user.Id,
                user.DisplayName,
                user.Email,
                user.Status,
                PendingInvitation.Of(user.Status, user.InvitationRequestedAt, user.InvitationEmailSentAt, now),
                positions.GetValueOrDefault(user.Id, [])))],
            nextCursor));
    }
}

/// <summary>A page of users.</summary>
/// <param name="Items">The users, sorted by name, then id.</param>
/// <param name="NextCursor">The cursor of the next page, or <see langword="null"/> on the last one.</param>
internal sealed record UserPage(IReadOnlyList<UserListItem> Items, string? NextCursor);

/// <summary>A user, with their pending invitation and the positions they hold now.</summary>
/// <param name="Id">The user.</param>
/// <param name="DisplayName">Their name, as the UI shows it.</param>
/// <param name="Email">Their address, or <see langword="null"/> when the identity provider sent none.</param>
/// <param name="Status">Whether they're invited, active or deactivated.</param>
/// <param name="Invitation">Their invitation, or <see langword="null"/> when they aren't invited: active or deactivated.</param>
/// <param name="Positions">Their current positions, the primary one first: none when they hold none. A deactivated user keeps theirs.</param>
internal sealed record UserListItem(
    UserId Id, string DisplayName, string? Email, UserStatus Status, PendingInvitation? Invitation, IReadOnlyList<CurrentPosition> Positions);
