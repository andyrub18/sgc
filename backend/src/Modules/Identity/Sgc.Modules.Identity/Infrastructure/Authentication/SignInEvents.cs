using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Sgc.Modules.Identity.Features.SignIn;

namespace Sgc.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// The OpenID Connect handler's events (ADR-0006): redirect URIs on the public origin, the user signed in to SGC with their SGC claims (D3),
/// only the ID token kept in the session (ADR-0021), and a sign-out URL that <c>POST /bff/logout</c> returns instead of a redirect.
/// </summary>
internal sealed partial class SignInEvents(IOptions<BffOptions> options, SignInUser signInUser, ILogger<SignInEvents> logger) : OpenIdConnectEvents
{
    // Where RedirectToIdentityProviderForSignOut leaves the provider's end-session URL for POST /bff/logout.
    internal const string SignOutUrlItem = "sgc:sign_out_url";

    /// <summary>Sends the provider back to <c>/signin-oidc</c> on the public origin, which its client lists as a redirect URI.</summary>
    public override Task RedirectToIdentityProvider(RedirectContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (options.Value.NormalizedPublicOrigin is { } origin)
        {
            // The handler also sends this value when it redeems the code, as the provider requires.
            context.ProtocolMessage.RedirectUri = origin + context.Options.CallbackPath;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The provider signed the user in. In order:
    /// <list type="number">
    ///   <item>removes any <c>sgc:*</c> claim the provider sent (ADR-0005);</item>
    ///   <item>signs the user in to the request's tenant, which finds them and never creates one (Phase 1 task D4). An account the tenant doesn't have
    ///   lands on <c>/?error=identity.user.not_invited</c>, and a deactivated user on <c>/?error=identity.user.deactivated</c>, without a session:
    ///   <c>SignInUser</c> has ended their sessions at the provider, so that another account can sign in;</item>
    ///   <item>adds <c>sgc:user_id</c> and <c>sgc:tenant_id</c> to the session;</item>
    ///   <item>keeps the ID token, and no other token, in the session cookie (ADR-0021), so that sign-out can send it as <c>id_token_hint</c>
    ///   and the provider ends its session without asking. The access token and the refresh token are never stored (ADR-0006).</item>
    /// </list>
    /// </summary>
    public override async Task TokenValidated(TokenValidatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var idToken = context.TokenEndpointResponse?.IdToken;
        if (string.IsNullOrEmpty(idToken) || context.SecurityToken is not { } token || context.Principal?.Identity is not ClaimsIdentity identity)
        {
            context.Fail("The token response has no ID token.");
            return;
        }

        SessionClaims.RemoveProviderClaims(context.Principal);

        var signedIn = await signInUser.HandleAsync(
            token.Issuer, token.Subject, context.Principal.FindFirstValue("email"), context.Principal.FindFirstValue("name"), context.HttpContext.RequestAborted);
        if (signedIn.IsFailure)
        {
            // SignInUser has logged it, with the user's id or the account's subject, and ended the account's sessions at the provider.
            context.Response.Redirect($"/?error={Uri.EscapeDataString(signedIn.Error.Code)}");
            context.HandleResponse();
            return;
        }

        SessionClaims.Add(identity, signedIn.Value.UserId, signedIn.Value.TenantId);
        context.Properties!.StoreTokens([new AuthenticationToken { Name = OpenIdConnectParameterNames.IdToken, Value = idToken }]);
    }

    /// <summary>
    /// Builds the provider's end-session URL, with <c>id_token_hint</c> and <c>post_logout_redirect_uri</c> on the public origin, and leaves it for
    /// <c>POST /bff/logout</c> instead of redirecting. The SPA signs out with <c>fetch</c>, which can't follow a redirect to another origin,
    /// so it navigates to that URL itself.
    /// </summary>
    public override Task RedirectToIdentityProviderForSignOut(RedirectContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (options.Value.NormalizedPublicOrigin is { } origin)
        {
            context.ProtocolMessage.PostLogoutRedirectUri = origin + context.Options.SignedOutCallbackPath;
        }

        // A provider whose metadata has no end_session_endpoint gets no URL, so POST /bff/logout returns "/": the URL would be relative,
        // and the SPA would load SGC's own origin with the ID token in the query string.
        if (!string.IsNullOrEmpty(context.ProtocolMessage.IssuerAddress))
        {
            // RP-Initiated Logout accepts the client's id too. With it, a session without an ID token still gets the provider's confirmation page instead of an error.
            context.ProtocolMessage.ClientId = context.Options.ClientId;
            context.HttpContext.Items[SignOutUrlItem] = context.ProtocolMessage.CreateLogoutRequestUrl();
        }

        context.HandleResponse();
        return Task.CompletedTask;
    }

    /// <summary>
    /// The provider's redirect to <c>/signout-callback-oidc</c> after it ended its session: on to the landing page. The handler would only redirect
    /// with the state it adds to the end-session URL when it redirects itself, which <see cref="RedirectToIdentityProviderForSignOut"/> prevents.
    /// </summary>
    public override Task SignedOutCallbackRedirect(RemoteSignOutContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Redirect("/");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    /// <summary>
    /// A sign-in that fails after leaving the provider (an expired or replayed attempt, cookies refused, an error from the provider) lands on the
    /// landing page instead of an error page. The user can sign in again from there.
    /// </summary>
    public override Task RemoteFailure(RemoteFailureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        LogSignInFailed(logger, context.Failure?.GetType().Name ?? "unknown", context.Failure?.Message ?? string.Empty);
        context.Response.Redirect("/");
        context.HandleResponse();
        return Task.CompletedTask;
    }

    // The message is the handler's own (such as "Correlation failed."), or the provider's error code: no personal data.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in failed after the identity provider: {FailureType}: {FailureMessage}")]
    private static partial void LogSignInFailed(ILogger logger, string failureType, string failureMessage);
}
