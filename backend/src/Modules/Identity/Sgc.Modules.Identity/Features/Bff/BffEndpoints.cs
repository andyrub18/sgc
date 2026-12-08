using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Http;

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

        bff.MapGet("/user", CurrentUser)
            .RequireAuthorization()
            .WithName("GetCurrentUser")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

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
    /// Anonymous, so that a browser whose session already ended still gets <c>/</c> instead of a 401.
    /// </summary>
    private static async Task<Ok<SignOutResponse>> SignOutAsync(HttpContext context, ClaimsPrincipal user, ILoggerFactory loggers)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return TypedResults.Ok(new SignOutResponse("/"));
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

    /// <summary><c>GET /bff/user</c>: the signed-in user, or 401. Task D3 adds the user's SGC record, and D4 the permissions.</summary>
    private static Ok<CurrentUserResponse> CurrentUser(ClaimsPrincipal user, HttpContext context)
    {
        context.Response.Headers[HeaderNames.CacheControl] = "no-store";
        return TypedResults.Ok(new CurrentUserResponse(user.FindFirstValue("name"), user.FindFirstValue("email")));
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

/// <summary>The signed-in user, as the identity provider describes them. Task D3 replaces it with the user's SGC record.</summary>
/// <param name="DisplayName">The <c>name</c> claim, when the provider sends one.</param>
/// <param name="Email">The <c>email</c> claim, when the provider sends one.</param>
internal sealed record CurrentUserResponse(string? DisplayName, string? Email);
