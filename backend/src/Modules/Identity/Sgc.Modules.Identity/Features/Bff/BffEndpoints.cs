using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.SignOut;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;

namespace Sgc.Modules.Identity.Features.Bff;

/// <summary>
/// The backend-for-frontend endpoints (task D2, ADR-0006): sign in, sign out and the current user. They're outside <c>/api</c>:
/// the browser navigates to <c>/bff/login</c>, and the SPA calls the other two.
/// </summary>
internal static partial class BffEndpoints
{
    // A return URL longer than this isn't one the SPA builds; it would also swell the state sent to the provider.
    private const int MaxReturnUrlLength = 2048;

    public static IEndpointRouteBuilder MapBffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var bff = endpoints.MapGroup("/bff").WithTags("bff");

        // A browser navigation, not an API call: left out of the OpenAPI document, so the web client has no method for it.
        bff.MapGet("/login", SignIn)
            .AllowAnonymous()
            .ExcludeFromDescription();

        bff.MapPost("/logout", SignOutAsync)
            .AllowAnonymous()
            .RequireCsrfHeader()
            .WithName("SignOut")
            .ProducesProblem(StatusCodes.Status403Forbidden);

        bff.MapGet("/user", CurrentUserAsync)
            .RequirePermission(IdentityPermissions.ManageOwnAccount)
            .WithName("GetCurrentUser")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    /// <summary>
    /// <c>GET /bff/login?returnUrl=/dashboard</c>: sends the browser to the provider's sign-in page, then back to <paramref name="returnUrl"/>.
    /// A signed-in user goes straight there. Only a local path is followed; anything else returns to <c>/</c>, so the endpoint can't redirect to another site.
    /// </summary>
    private static Results<RedirectHttpResult, ChallengeHttpResult> SignIn(HttpContext context, string? returnUrl)
    {
        var target = LocalReturnUrl(returnUrl);

        return context.User.Identity?.IsAuthenticated == true
            ? TypedResults.LocalRedirect(target)
            : TypedResults.Challenge(new AuthenticationProperties { RedirectUri = target }, [BffAuthentication.OpenIdConnectScheme]);
    }

    /// <summary>
    /// <c>POST /bff/logout</c>, with <c>X-CSRF: 1</c>: ends the session and returns the URL that ends the provider's session too.
    /// The SPA navigates to it; the provider then comes back to <c>/signout-callback-oidc</c>, which redirects to <c>/</c>.
    /// Anonymous, so that a browser whose session already ended still gets <c>/</c> instead of a 401. A sign-out with a session publishes
    /// <c>UserSignedOut</c> first (ADR-0014).
    /// </summary>
    private static async Task<Ok<SignOutResponse>> SignOutAsync(HttpContext context, ClaimsPrincipal user, SignOutUser signOutUser, ILoggerFactory loggers)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return TypedResults.Ok(new SignOutResponse("/"));
        }

        if (user.FindUserId() is { } userId)
        {
            await signOutUser.HandleAsync(userId, context.RequestAborted);
        }

        // The cookie handler keeps the ticket it read for the rest of the request, so the OpenID Connect handler still finds the ID token
        // for id_token_hint after the cookie is deleted. SignInEvents leaves the provider's URL instead of redirecting.
        await context.SignOutAsync(BffAuthentication.CookieScheme);
        try
        {
            await context.SignOutAsync(BffAuthentication.OpenIdConnectScheme);
        }
        catch (InvalidOperationException exception)
        {
            // The provider's metadata can't be read (the provider is down, and the Host has none cached since it started). The session still ends:
            // a 500 would clear the response's headers, the cookie's deletion with them. The provider's session stays until its own timeout.
            LogProviderSignOutFailed(loggers.CreateLogger(typeof(BffEndpoints).FullName!), exception);
            return TypedResults.Ok(new SignOutResponse("/"));
        }

        return TypedResults.Ok(new SignOutResponse(context.Items[SignInEvents.SignOutUrlItem] as string ?? "/"));
    }

    /// <summary>
    /// <c>GET /bff/user</c>: the signed-in user's SGC record. A 401 means no session, and a 404 that the session's user has no record in the request's tenant.
    /// ADR-0006 also lists a permissions summary, which isn't here yet (phase spec, G6).
    /// </summary>
    private static async Task<Results<Ok<CurrentUserResponse>, ProblemHttpResult>> CurrentUserAsync(
        ClaimsPrincipal user, HttpContext context, IdentityDbContext db, CancellationToken ct)
    {
        context.Response.Headers[HeaderNames.CacheControl] = "no-store";

        // The session always has the id: SessionCookieEvents ends one without it.
        if (user.FindUserId() is not { } userId)
        {
            return IdentityErrors.UserNotFound.ToProblem();
        }

        // The query filter keeps the user to the request's tenant.
        var current = await db.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new CurrentUserResponse(
                candidate.Id, candidate.DisplayName, candidate.Email, candidate.Locale, candidate.Theme, candidate.TourCompleted))
            .SingleOrDefaultAsync(ct);

        return current is null ? IdentityErrors.UserNotFound.ToProblem() : TypedResults.Ok(current);
    }

    /// <summary>
    /// <paramref name="returnUrl"/> when it's a path on this site (<c>/…</c>), else <c>/</c>. Refused: absolute URLs, protocol-relative ones
    /// (<c>//host</c>, <c>/\host</c>), very long values, and any character outside printable ASCII:
    /// <list type="bullet">
    ///   <item>control characters, which browsers drop before reading the URL (<c>/\t/host</c> becomes <c>//host</c>);</item>
    ///   <item>other characters, which Kestrel refuses in the <c>Location</c> header, so the redirect would fail after the user signed in.
    ///   A browser's <c>location.pathname</c> and <c>location.search</c> are already percent-encoded ASCII.</item>
    /// </list>
    /// </summary>
    internal static string LocalReturnUrl(string? returnUrl) =>
        returnUrl is { Length: > 0 and <= MaxReturnUrlLength }
        && returnUrl[0] == '/'
        && (returnUrl.Length == 1 || (returnUrl[1] != '/' && returnUrl[1] != '\\'))
        && returnUrl.All(character => character is >= ' ' and <= '~')
            ? returnUrl
            : "/";

    // The exception says which metadata address failed: no personal data.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Signed out of the session only: the identity provider's metadata can't be read")]
    private static partial void LogProviderSignOutFailed(ILogger logger, Exception exception);
}

/// <summary>Where the SPA sends the browser to finish signing out: the provider's end-session URL, or <c>/</c> when there was no session.</summary>
/// <param name="RedirectUrl">An absolute URL at the provider, or <c>/</c>.</param>
internal sealed record SignOutResponse(string RedirectUrl);

/// <summary>The signed-in user: their name and email from the identity provider, and their preferences in SGC.</summary>
/// <param name="Id">The user's id in SGC.</param>
/// <param name="DisplayName">The name to show: the provider's name, else the email, else the provider's id for the user.</param>
/// <param name="Email">The provider's email for the user, if it has one.</param>
/// <param name="Locale">The language the user picked (<c>fr</c>, <c>ht</c> or <c>en</c>), or <see langword="null"/> before they pick one.</param>
/// <param name="Theme">The theme the user picked (<c>light</c> or <c>dark</c>), or <see langword="null"/> before they pick one.</param>
/// <param name="TourCompleted">Whether the user finished or dismissed the product tour.</param>
internal sealed record CurrentUserResponse(UserId Id, string DisplayName, string? Email, string? Locale, string? Theme, bool TourCompleted);
