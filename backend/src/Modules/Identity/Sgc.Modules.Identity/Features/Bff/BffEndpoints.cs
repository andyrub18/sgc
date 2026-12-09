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
using Sgc.Modules.Tenancy.Contracts.Queries;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Kernel;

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
    /// <c>GET /bff/user</c>: what the SPA's shell needs from one call (ADR-0006). The signed-in user's SGC record, the request's tenant's branding (D5),
    /// and the permissions the user holds (D5). A 401 means no session, and a 404 that the session's user has no record in the request's tenant.
    /// </summary>
    /// <remarks>
    /// The permissions are worked out on each request, never kept in the session cookie, which stays in one chunk (ADR-0021).
    /// They're for the UI to hide what the user can't do: every endpoint still checks its own.
    /// </remarks>
    private static async Task<Results<Ok<CurrentUserResponse>, ProblemHttpResult>> CurrentUserAsync(
        ClaimsPrincipal user,
        HttpContext context,
        IdentityDbContext db,
        ITenancyQueries tenancy,
        PermissionCatalog catalog,
        IPermissionResolver resolver,
        CancellationToken ct)
    {
        context.Response.Headers[HeaderNames.CacheControl] = "no-store";

        // The session always has the id: SessionCookieEvents ends one without it.
        if (user.FindUserId() is not { } userId)
        {
            return IdentityErrors.UserNotFound.ToProblem();
        }

        // The query filter keeps the user to the request's tenant.
        var record = await db.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new { candidate.Id, candidate.DisplayName, candidate.Email, candidate.Locale, candidate.Theme, candidate.TourCompleted })
            .SingleOrDefaultAsync(ct);

        if (record is null)
        {
            return IdentityErrors.UserNotFound.ToProblem();
        }

        var branding = await tenancy.GetBrandingAsync(ct);
        return TypedResults.Ok(new CurrentUserResponse(
            record.Id,
            record.DisplayName,
            record.Email,
            record.Locale,
            record.Theme,
            record.TourCompleted,
            new CurrentTenantResponse(branding.DisplayName, branding.AccentColor),
            await HeldPermissionsAsync(user, catalog, resolver, ct)));
    }

    /// <summary>
    /// The catalog's permissions that <paramref name="user"/> holds in any scope (the endpoint-level check, ADR-0007), in the catalog's ordinal order.
    /// The resolver answers for one permission at a time, so it's asked for each: <c>sgc-admin</c>'s "every permission" is the whole catalog.
    /// </summary>
    private static async Task<List<string>> HeldPermissionsAsync(
        ClaimsPrincipal user, PermissionCatalog catalog, IPermissionResolver resolver, CancellationToken ct)
    {
        var held = new List<string>();
        foreach (var permission in catalog.Names)
        {
            if (await resolver.HasPermissionAsync(user, permission, ct))
            {
                held.Add(permission);
            }
        }

        return held;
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

/// <summary>
/// The signed-in user: their name and email from the identity provider, their preferences in SGC, the tenant they're signed in to, and what they may do.
/// </summary>
/// <param name="Id">The user's id in SGC.</param>
/// <param name="DisplayName">The name to show: the provider's name, else the email, else the provider's id for the user.</param>
/// <param name="Email">The provider's email for the user, if it has one.</param>
/// <param name="Locale">The language the user picked (<c>fr</c>, <c>ht</c> or <c>en</c>), or <see langword="null"/> before they pick one.</param>
/// <param name="Theme">The theme the user picked (<c>light</c> or <c>dark</c>), or <see langword="null"/> before they pick one.</param>
/// <param name="TourCompleted">Whether the user finished or dismissed the product tour.</param>
/// <param name="Tenant">The request's tenant, as the UI shows it.</param>
/// <param name="Permissions">The names of the permissions the user holds in any scope, such as <c>tenancy.branding.manage</c>, in ordinal order.
/// For showing or hiding what the user can do: the API still checks each request.</param>
internal sealed record CurrentUserResponse(
    UserId Id,
    string DisplayName,
    string? Email,
    string? Locale,
    string? Theme,
    bool TourCompleted,
    CurrentTenantResponse Tenant,
    IReadOnlyList<string> Permissions);

/// <summary>The tenant that the user is signed in to, as the UI shows it.</summary>
/// <param name="DisplayName">The organization's name.</param>
/// <param name="AccentColor">The UI's accent color, lowercase <c>#rrggbb</c>, with readable white or near-black text on it.</param>
internal sealed record CurrentTenantResponse(string DisplayName, string AccentColor);
