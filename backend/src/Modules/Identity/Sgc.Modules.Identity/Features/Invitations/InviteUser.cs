using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Invitations;

/// <summary>
/// <c>POST /api/v1/users/invitations</c>: an administrator invites a user by their address, names and language (Phase 1 task D3, ADR-0027).
/// The identity provider then emails them a link to choose a password: <c>UserInvited</c>'s handler asks it to.
/// </summary>
internal static partial class InviteUser
{
    /// <summary>The longest first or last name: Keycloak takes 255, and the display name, both joined, 200.</summary>
    public const int NameMaxLength = 100;

    public static RouteGroupBuilder MapInviteUser(this RouteGroupBuilder users)
    {
        users.MapPost("/invitations", HandleAsync)
            .RequirePermission(IdentityPermissions.ManageUsers)
            .WithName("InviteUser")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return users;
    }

    /// <summary>
    /// The characters Keycloak refuses in a name (its validator <c>person-name-prohibited-characters</c>), as of 26.8.2: refused here with a field's code,
    /// rather than by Keycloak with <c>identity.provider.refused</c>. The contract tests check that Keycloak refuses each of them.
    /// </summary>
    [GeneratedRegex("""^[^<>&"$%!#?§;*~/\\|^=\[\]{}()\p{Cc}\u2028\u2029]+\z""")]
    internal static partial Regex PersonName();

    private static async Task<Results<Created<InvitedUserResponse>, ProblemHttpResult>> HandleAsync(
        InviteUserRequest request, ClaimsPrincipal principal, UserInvitations invitations, CancellationToken ct)
    {
        // RequirePermission let only a session through, and every session has SGC's user id (D3).
        var invitedBy = principal.FindUserId() ?? throw new InvalidOperationException("The session has no SGC user id.");

        var invited = await invitations.InviteAsync(new Invitation(request.Email, request.FirstName, request.LastName, request.Language), invitedBy, ct);
        if (invited.Error is { } error)
        {
            return error.ToProblem();
        }

        return TypedResults.Created($"/api/v1/users/{invited.Value}", new InvitedUserResponse(invited.Value));
    }
}

/// <summary>A user to invite.</summary>
/// <param name="Email">Their address, which the identity provider's email goes to. No user of the tenant may have it, whatever the case of its ASCII letters.</param>
/// <param name="FirstName">1 to 100 characters, without <c>&lt;&gt;&amp;"$%!#?§;*~/\|^=[]{}()</c>, which the identity provider refuses. Stored trimmed.</param>
/// <param name="LastName">As the first name. Both are required: the identity provider's account set-up stalls without them.</param>
/// <param name="Language">
/// <c>fr</c>, <c>ht</c> or <c>en</c>, one the tenant enables: the user's own language in SGC, and that of the identity provider's email and pages
/// for a new account (an account the provider had already keeps its own). Left out, the invitation is in the tenant's default language,
/// and the user follows that default.
/// </param>
internal sealed record InviteUserRequest(string Email, string FirstName, string LastName, string? Language = null);

/// <summary>The invited user.</summary>
/// <param name="Id">Their id in SGC.</param>
internal sealed record InvitedUserResponse(UserId Id);

internal sealed class InviteUserRequestValidator : IRequestValidator<InviteUserRequest>
{
    public void Validate(InviteUserRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        var email = request.Email?.Trim();
        errors.Required(nameof(request.Email), email).Length(nameof(request.Email), email, 1, EmailAddress.MaxLength);
        if (!errors.Has(nameof(request.Email)) && !EmailAddress.IsValid(email))
        {
            errors.Add(nameof(request.Email), ValidationCodes.Format);
        }

        ValidateName(errors, nameof(request.FirstName), request.FirstName);
        ValidateName(errors, nameof(request.LastName), request.LastName);

        if (request.Language is not null && !Locales.Supported.Contains(request.Language))
        {
            errors.Add(nameof(request.Language), IdentityErrors.InvitationLanguageNotSupported);
        }
    }

    private static void ValidateName(ValidationErrors errors, string field, string? name)
    {
        var trimmed = name?.Trim();
        errors.Required(field, trimmed).Length(field, trimmed, 1, InviteUser.NameMaxLength).Matches(field, trimmed, InviteUser.PersonName());
    }
}
