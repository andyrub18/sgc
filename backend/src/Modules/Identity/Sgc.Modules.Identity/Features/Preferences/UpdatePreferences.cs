using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Features.Preferences;

/// <summary><c>PATCH /api/v1/me/preferences</c>: the signed-in user changes their language, their theme, or whether they finished the product tour.</summary>
internal static class UpdatePreferences
{
    public static RouteGroupBuilder MapUpdatePreferences(this RouteGroupBuilder me)
    {
        // Every signed-in user holds the permission, and changes only their own preferences: the user comes from the session, never from the request.
        me.MapPatch("/preferences", HandleAsync)
            .RequirePermission(IdentityPermissions.ManageOwnAccount)
            .WithName("UpdateMyPreferences")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return me;
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(
        UpdatePreferencesRequest request, ClaimsPrincipal principal, IdentityDbContext db, CancellationToken ct)
    {
        // The query filter keeps the user to the request's tenant. The session's validation already ended another tenant's session (Phase 1 task D5).
        var user = principal.FindUserId() is { } userId ? await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, ct) : null;
        if (user is null)
        {
            return IdentityErrors.UserNotFound.ToProblem();
        }

        user.ChangePreferences(request.Locale, request.Theme, request.TourCompleted);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}

/// <summary>The preferences to change. A property left out, or <see langword="null"/>, keeps its value.</summary>
/// <param name="Locale">The UI's language: <c>fr</c>, <c>ht</c> or <c>en</c>.</param>
/// <param name="Theme">The UI's theme: <c>light</c> or <c>dark</c>.</param>
/// <param name="TourCompleted">Whether the user finished or dismissed the product tour; <see langword="false"/> shows it again.</param>
/// <remarks>The defaults keep each property optional in the OpenAPI document, so the web client can send one alone.</remarks>
internal sealed record UpdatePreferencesRequest(string? Locale = null, string? Theme = null, bool? TourCompleted = null);

internal sealed class UpdatePreferencesRequestValidator : IRequestValidator<UpdatePreferencesRequest>
{
    public void Validate(UpdatePreferencesRequest request, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(errors);

        if (request.Locale is not null && !Locales.Supported.Contains(request.Locale))
        {
            errors.Add(nameof(request.Locale), IdentityErrors.LocaleNotSupported);
        }

        if (request.Theme is not null && !User.SupportedThemes.Contains(request.Theme))
        {
            errors.Add(nameof(request.Theme), IdentityErrors.ThemeNotSupported);
        }
    }
}
