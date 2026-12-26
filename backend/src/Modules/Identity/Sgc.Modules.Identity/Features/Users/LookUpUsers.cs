using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Users;

/// <summary>
/// <c>GET /api/v1/users/lookup?q=</c>: the users to choose from in a picker, by a part of their name or address (Phase 1 task D6). Every signed-in user
/// may ask (<c>identity.users.lookup</c>, EveryUser), so it gives a name and an address only, never a deactivated user, and at most 20 users.
/// </summary>
/// <remarks>
/// It isn't a list to page through: whoever doesn't find a user types more. Those with a word of their name that starts with the text come first, so that
/// twenty Adrianas don't hide Ana (<see cref="UserSearch.BestFirst"/>; owner's decision, 2026-12-26).
/// </remarks>
internal static class LookUpUsers
{
    public const int MaxUsers = 20;

    public const int MinLength = 2;

    public static RouteGroupBuilder MapLookUpUsers(this RouteGroupBuilder users)
    {
        users.MapGet("/lookup", HandleAsync)
            .RequirePermission(IdentityPermissions.LookUpUsers)
            .WithName("LookUpUsers")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return users;
    }

    private static async Task<Ok<UserLookup>> HandleAsync([AsParameters] LookUpUsersRequest request, IdentityDbContext db, CancellationToken ct)
    {
        // The validator accepted the request: it has a text to look for.
        var words = UserSearch.Words(request.Q!);

        // The query filter and row-level security keep it to the request's tenant (ADR-0005).
        var found = await db.Users.AsNoTracking()
            .Where(user => user.Status != UserStatus.Deactivated)
            .Matching(words)
            .BestFirst(words)
            .Select(user => new UserLookupItem(user.Id, user.DisplayName, user.Email))
            .Take(MaxUsers)
            .ToListAsync(ct);
        return TypedResults.Ok(new UserLookup(found));
    }
}

/// <summary>Whom to look for.</summary>
/// <param name="Q">
/// A part of the name or the address: 2 to 100 characters on one line, trimmed, and at most 10 words, each of which must be in one or the other,
/// in any order, whatever the case and the accents. Required, which the validator checks, so that a request without it gets
/// <c>validation.required</c> rather than a binding failure.
/// </param>
internal sealed record LookUpUsersRequest([FromQuery(Name = "q")] string? Q);

internal sealed class LookUpUsersRequestValidator : IRequestValidator<LookUpUsersRequest>
{
    public void Validate(LookUpUsersRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        errors.Required(nameof(request.Q), request.Q);
        UserSearch.Validate(errors, nameof(request.Q), request.Q, LookUpUsers.MinLength);
    }
}

/// <summary>The users found.</summary>
/// <param name="Items">At most 20, those with a word of their name that starts with the text first, then by name. 20 may mean that there are more.</param>
internal sealed record UserLookup(IReadOnlyList<UserLookupItem> Items);

/// <summary>A user to choose.</summary>
/// <param name="Id">The user.</param>
/// <param name="DisplayName">Their name, as the UI shows it.</param>
/// <param name="Email">Their address, or <see langword="null"/> when the identity provider sent none. It tells two users of one name apart.</param>
internal sealed record UserLookupItem(UserId Id, string DisplayName, string? Email);
