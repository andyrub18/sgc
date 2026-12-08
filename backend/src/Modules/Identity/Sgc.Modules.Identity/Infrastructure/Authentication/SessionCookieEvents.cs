using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Sgc.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// The session cookie's events (ADR-0006): no request is ever redirected to sign in, and a session ends at the latest
/// <see cref="BffOptions.SessionAbsoluteTimeout"/> after sign-in, however active it is.
/// </summary>
internal sealed class SessionCookieEvents(IOptions<BffOptions> options, TimeProvider clock) : CookieAuthenticationEvents
{
    // The instant the session ends, kept in the ticket. The cookie handler resets IssuedUtc each time it renews the cookie, so it can't tell.
    internal const string SessionEndsItem = "sgc:session_ends";

    /// <summary>
    /// A request without a valid session gets 401, never a redirect: the SPA then sends the browser to <c>/bff/login</c> (ADR-0006).
    /// That applies to <c>/api</c> and to every other endpoint, since the cookie is the default challenge scheme.
    /// </summary>
    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    /// <summary>A signed-in user without the right gets 403, never a redirect.</summary>
    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stamps the end of the new session. Renewing the cookie doesn't sign in again, so the end stays the same; and signing in again with the session's
    /// own properties, as reissuing the cookie would, keeps the end it has.
    /// </summary>
    public override Task SigningIn(CookieSigningInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var ends = clock.GetUtcNow() + options.Value.SessionAbsoluteTimeout;
        context.Properties.Items.TryAdd(SessionEndsItem, ends.ToString("O", CultureInfo.InvariantCulture));
        return Task.CompletedTask;
    }

    /// <summary>Ends a session past its absolute end, or without one, before the handler renews its cookie.</summary>
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Properties.Items.TryGetValue(SessionEndsItem, out var value)
            && DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ends)
            && clock.GetUtcNow() < ends)
        {
            return;
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}
