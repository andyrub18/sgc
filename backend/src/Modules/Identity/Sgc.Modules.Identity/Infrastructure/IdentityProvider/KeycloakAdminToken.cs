using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>
/// The access token of the service account <c>sgc-admin-api</c> for Keycloak's Admin API (ADR-0027, Phase 1 task D2): one per Host, kept
/// until shortly before it expires. The client credentials grant gives no refresh token, so a new token is asked with the client's secret.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>One request asks for a token at a time, and every call that needs one meanwhile waits for it, rather than asking Keycloak too:
/// they share its token or its failure. The request belongs to no call: a call stops waiting when its caller cancels or its deadline passes,
/// and the request goes on, within the token client's timeout, for the others. A call after a failure asks again.</item>
/// <item>A call the Admin API answered 401 discards its token (<see cref="Discard"/>), and asks again once: the realm may have revoked it,
/// or its keys changed.</item>
/// <item>The secret goes in the request's <c>Authorization</c> header (<c>client_secret_basic</c>, RFC 6749 section 2.3.1), whose value
/// the HTTP client's logs leave out. Neither the secret nor a token is ever logged.</item>
/// </list>
/// </remarks>
internal sealed partial class KeycloakAdminToken
{
    /// <summary>The named HTTP client that asks for tokens.</summary>
    public const string HttpClientName = "Sgc.Identity.KeycloakAdminToken";

    private const string Operation = "GetToken";

    // A token is renewed this long before it expires, so that a call never leaves with a token that expires on its way.
    // Keycloak's tokens live 5 minutes by default.
    private static readonly TimeSpan _renewalMargin = TimeSpan.FromSeconds(30);

    private readonly IHttpClientFactory _httpClients;
    private readonly KeycloakEndpoints _endpoints;
    private readonly IOptions<IdentityProviderOptions> _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<KeycloakAdminToken> _logger;
    private readonly Lock _gate = new();
    private Token? _current;
    private Task<Token?>? _asking;

    public KeycloakAdminToken(
        IHttpClientFactory httpClients,
        KeycloakEndpoints endpoints,
        IOptions<IdentityProviderOptions> options,
        TimeProvider clock,
        ILogger<KeycloakAdminToken> logger)
    {
        _httpClients = httpClients;
        _endpoints = endpoints;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>A token that won't expire within the renewal margin, asked for if there is none; or <c>identity.provider.unavailable</c>.</summary>
    public async Task<Result<string>> GetAsync(CancellationToken ct)
    {
        if (Usable(Volatile.Read(ref _current)) is { } cached)
        {
            return cached;
        }

        Task<Token?> asking;
        lock (_gate)
        {
            // A request may have ended since the first look.
            if (Usable(_current) is { } asked)
            {
                return asked;
            }

            // A request that ended either failed or gave a token that's no longer usable: this call asks again.
            // Task.Run starts it outside the lock.
            if (_asking is not { IsCompleted: false })
            {
                _asking = Task.Run(AskAndKeepAsync);
            }

            asking = _asking;
        }

        var token = await asking.WaitAsync(ct);
        return token is null ? IdentityErrors.IdentityProviderUnavailable : token.Value;
    }

    /// <summary>
    /// Forgets <paramref name="accessToken"/>, which the Admin API refused, so that the next call asks for a new one.
    /// A newer token, which another call asked for since, stays.
    /// </summary>
    public void Discard(string accessToken)
    {
        var current = Volatile.Read(ref _current);
        if (current is not null && string.Equals(current.Value, accessToken, StringComparison.Ordinal))
        {
            Interlocked.CompareExchange(ref _current, null, current);
        }
    }

    private string? Usable(Token? token) => token is not null && _clock.GetUtcNow() < token.RenewAt ? token.Value : null;

    // Asks without a caller's cancellation, since the calls that wait share it: the token client's timeout bounds it.
    private async Task<Token?> AskAndKeepAsync()
    {
        var token = await AskAsync(CancellationToken.None);
        if (token is not null)
        {
            Volatile.Write(ref _current, token);
        }

        return token;
    }

    private async Task<Token?> AskAsync(CancellationToken ct)
    {
        var client = _options.Value.Admin;
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoints.TokenEndpoint)
        {
            Content = new FormUrlEncodedContent([KeyValuePair.Create("grant_type", "client_credentials")]),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", BasicCredentials(client.ClientId!, client.ClientSecret!));

        // The token's life starts at Keycloak once it's asked for, so it's counted from before the request.
        var askedAt = _clock.GetUtcNow();
        using var http = _httpClients.CreateClient(HttpClientName);
        using var response = await http.TrySendAsync(request, _logger, Operation, ct);
        if (response is null)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            var (_, error) = await KeycloakHttp.ReadErrorAsync(response, ct);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
            {
                LogCredentialsRefused(_logger, client.ClientId!, (int)response.StatusCode, error);
            }
            else
            {
                LogFailed(_logger, client.ClientId!, (int)response.StatusCode, error);
            }

            return null;
        }

        if (await ReadTokenAsync(response, ct) is not { } read)
        {
            LogUnreadable(_logger, client.ClientId!);
            return null;
        }

        // A token that lives less than twice the margin is renewed halfway through its life.
        var renewAfter = read.Lifetime > 2 * _renewalMargin ? read.Lifetime - _renewalMargin : read.Lifetime / 2;
        return new Token(read.Value, askedAt + renewAfter);
    }

    // RFC 6749 section 2.3.1: the client id and secret are form-encoded before they're joined and encoded in base64.
    private static string BasicCredentials(string clientId, string clientSecret) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{WebUtility.UrlEncode(clientId)}:{WebUtility.UrlEncode(clientSecret)}"));

    private static async Task<(string Value, TimeSpan Lifetime)?> ReadTokenAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = body.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("access_token", out var accessToken) && accessToken.ValueKind == JsonValueKind.String
                && accessToken.GetString() is { Length: > 0 } value
                && root.TryGetProperty("expires_in", out var expiresIn) && expiresIn.ValueKind == JsonValueKind.Number
                && expiresIn.TryGetInt32(out var seconds) && seconds > 0)
            {
                return (value, TimeSpan.FromSeconds(seconds));
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Token(string Value, DateTimeOffset RenewAt);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Keycloak refused the credentials of the client {ClientId} ({Status}, {OAuthError}): check IdentityProvider:Admin:ClientSecret, "
            + "and that the realm has this client, confidential, with a service account")]
    private static partial void LogCredentialsRefused(ILogger logger, string clientId, int status, string? oAuthError);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak's token endpoint answered the client {ClientId} with {Status} ({OAuthError})")]
    private static partial void LogFailed(ILogger logger, string clientId, int status, string? oAuthError);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak's token endpoint answered the client {ClientId} without a usable access token")]
    private static partial void LogUnreadable(ILogger logger, string clientId);
}
