using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Domain;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>
/// <see cref="IIdentityProviderAdmin"/> when <c>IdentityProvider:Authority</c> isn't a Keycloak realm's URL. Signing in works with any OpenID Connect
/// provider through configuration alone (ADR-0006), so the Host starts. But inviting needs an adapter for the provider, and only Keycloak's exists (ADR-0027).
/// Every call logs an error that names the cause and is <c>identity.provider.unavailable</c>, without calling anything.
/// </summary>
internal sealed partial class UnsupportedIdentityProviderAdmin : IIdentityProviderAdmin
{
    private readonly ILogger<UnsupportedIdentityProviderAdmin> _logger;

    public UnsupportedIdentityProviderAdmin(ILogger<UnsupportedIdentityProviderAdmin> logger) => _logger = logger;

    public Task<Result<ProviderUser>> CreateOrFindUserAsync(NewProviderUser user, CancellationToken ct) =>
        Task.FromResult<Result<ProviderUser>>(Unavailable("CreateUser"));

    public Task<Result> SendSetUpEmailAsync(string subject, TimeSpan lifespan, CancellationToken ct) =>
        Task.FromResult<Result>(Unavailable("SendSetUpEmail"));

    public Task<Result> SetEnabledAsync(string subject, bool enabled, CancellationToken ct) =>
        Task.FromResult<Result>(Unavailable(enabled ? "EnableUser" : "DisableUser"));

    public Task<Result> EndSessionsAsync(string subject, CancellationToken ct) => Task.FromResult<Result>(Unavailable("EndSessions"));

    private Error Unavailable(string operation)
    {
        LogUnsupported(_logger, operation);
        return IdentityErrors.IdentityProviderUnavailable;
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "{Operation} needs the Admin API of a Keycloak realm, and IdentityProvider:Authority isn't a realm's URL, ending in /realms/ and its name: "
            + "users sign in, but inviting, deactivating and reactivating them fail, and a refused sign-in leaves the provider's session (ADR-0027)")]
    private static partial void LogUnsupported(ILogger logger, string operation);
}
