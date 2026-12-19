using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>
/// <see cref="IIdentityProviderAdmin"/> for Keycloak's Admin REST API (ADR-0027, Phase 1 task D2), with <see cref="HttpClient"/> and no package.
/// It calls as the service account of <c>sgc-admin-api</c> (<see cref="KeycloakAdminToken"/>), below the realm's Admin API (<see cref="KeycloakEndpoints"/>).
/// </summary>
/// <remarks>
/// Keycloak's answers, as the contract tests check them against the pinned image (<c>IdentityProviderAdminTests</c>):
/// <list type="bullet">
/// <item>2xx: done. A created user's id is the last segment of <c>Location</c>.</item>
/// <item>409 on a new user: a user has that address already, and is found by it (<c>exact=true</c> matches whatever the case).</item>
/// <item>404 on a user: <c>identity.provider.user_not_found</c>.</item>
/// <item>400: <c>identity.provider.refused</c>, such as a name over 255 characters or a set-up email to a disabled user.</item>
/// <item>401 with a token Keycloak gave: the token is discarded, and the call made once more with a new one.</item>
/// <item>401 again, 403 (the client lacks <c>kc-admin-api</c>, the role <c>manage-users</c> or its scope mapping), 429, 5xx (an SMTP failure
/// while sending the email is a 500), a timeout or a network failure: <c>identity.provider.unavailable</c>.</item>
/// </list>
/// Each call has one deadline (<see cref="IdentityProviderAdminRegistration.Timeout"/>) for all its requests: the token, the second attempt after a 401,
/// and the search after a 409. Past it, the call is <c>identity.provider.unavailable</c>; the caller's own cancellation still throws.
/// Each call is logged with its operation, the status and the user's subject, never an address, a name or a body: the HTTP client's own logs
/// leave out the query string, where the search by address puts it, and the header values (.NET 9 and later).
/// </remarks>
internal sealed partial class KeycloakIdentityProviderAdmin : IIdentityProviderAdmin
{
    // The set-up email's link verifies the address, then asks for a password, on Keycloak's pages (ADR-0027).
    private static readonly string[] _setUpActions = ["VERIFY_EMAIL", "UPDATE_PASSWORD"];

    private readonly HttpClient _http;
    private readonly KeycloakAdminToken _token;
    private readonly IOptions<IdentityProviderOptions> _options;
    private readonly ILogger<KeycloakIdentityProviderAdmin> _logger;
    private readonly TimeSpan _deadline;

    public KeycloakIdentityProviderAdmin(
        HttpClient http, KeycloakAdminToken token, IOptions<IdentityProviderOptions> options, ILogger<KeycloakIdentityProviderAdmin> logger)
        : this(http, token, options, logger, IdentityProviderAdminRegistration.Timeout)
    {
    }

    // For the unit tests, which can't wait 10 seconds. The typed client's factory sees only public constructors.
    internal KeycloakIdentityProviderAdmin(
        HttpClient http, KeycloakAdminToken token, IOptions<IdentityProviderOptions> options, ILogger<KeycloakIdentityProviderAdmin> logger, TimeSpan deadline)
    {
        _http = http;
        _token = token;
        _options = options;
        _logger = logger;
        _deadline = deadline;
    }

    public Task<Result<ProviderUser>> CreateOrFindUserAsync(NewProviderUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.Email);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.FirstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.LastName);
        ArgumentException.ThrowIfNullOrWhiteSpace(user.Locale);

        return WithinDeadlineAsync(Operations.CreateUser, deadline => CreateOrFindAsync(user, deadline), ct);
    }

    public Task<Result> SendSetUpEmailAsync(string subject, TimeSpan lifespan, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentOutOfRangeException.ThrowIfLessThan(lifespan, TimeSpan.FromSeconds(1));

        // With client_id and no redirect_uri, Keycloak's last page links to the web client's home URL: SGC's landing page (ADR-0027).
        var seconds = ((long)lifespan.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        var clientId = Uri.EscapeDataString(_options.Value.ClientId!);
        return WithinDeadlineAsync(
            Operations.SendSetUpEmail,
            deadline => UserCallAsync(
                Operations.SendSetUpEmail,
                subject,
                () => new HttpRequestMessage(HttpMethod.Put, $"{UserPath(subject)}/execute-actions-email?client_id={clientId}&lifespan={seconds}")
                {
                    Content = JsonContent.Create(_setUpActions),
                },
                deadline),
            ct);
    }

    public Task<Result> SetEnabledAsync(string subject, bool enabled, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        // Only `enabled`: Keycloak keeps what the representation leaves out (names, address, locale), which the contract tests check
        // at each upgrade, since a partial update cleared the names in Keycloak 24.0.2.
        var operation = enabled ? Operations.EnableUser : Operations.DisableUser;
        return WithinDeadlineAsync(
            operation,
            deadline => UserCallAsync(
                operation,
                subject,
                () => new HttpRequestMessage(HttpMethod.Put, UserPath(subject)) { Content = JsonContent.Create(new { enabled }) },
                deadline),
            ct);
    }

    public Task<Result> EndSessionsAsync(string subject, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        return WithinDeadlineAsync(
            Operations.EndSessions,
            deadline => UserCallAsync(Operations.EndSessions, subject, () => new HttpRequestMessage(HttpMethod.Post, $"{UserPath(subject)}/logout"), deadline),
            ct);
    }

    private static string UserPath(string subject) => $"users/{Uri.EscapeDataString(subject)}";

    // A created user's id: the segment after users/ that ends the Location Keycloak answers with, as long as a subject may be.
    // Only the path's end is read: Keycloak builds the URL on its public hostname when one is set, which may not be the URL SGC calls.
    private static string? SubjectOf(Uri? location)
    {
        if (location is not { IsAbsoluteUri: true } || location.Segments is not [.., "users/", var last] || last.EndsWith('/'))
        {
            return null;
        }

        var subject = Uri.UnescapeDataString(last);
        return subject.Length is > 0 and <= User.SubjectMaxLength ? subject : null;
    }

    private Task<Result> WithinDeadlineAsync(string operation, Func<CancellationToken, Task<Result>> call, CancellationToken ct) =>
        WithinDeadlineAsync<Result>(operation, call, IdentityErrors.IdentityProviderUnavailable, ct);

    private Task<Result<T>> WithinDeadlineAsync<T>(string operation, Func<CancellationToken, Task<Result<T>>> call, CancellationToken ct) =>
        WithinDeadlineAsync<Result<T>>(operation, call, IdentityErrors.IdentityProviderUnavailable, ct);

    // Runs the call with a token that the caller's cancellation and the deadline both cancel: the deadline's makes it unavailable.
    private async Task<TResult> WithinDeadlineAsync<TResult>(
        string operation, Func<CancellationToken, Task<TResult>> call, TResult unavailable, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_deadline);
        try
        {
            return await call(deadline.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            KeycloakHttp.LogTimedOut(_logger, operation, _deadline);
            return unavailable;
        }
    }

    private async Task<Result<ProviderUser>> CreateOrFindAsync(NewProviderUser user, CancellationToken ct)
    {
        // No credential: the set-up email asks for the password. The address stays unverified until its link is opened (ADR-0027).
        var sent = await SendAsync(
            Operations.CreateUser,
            () => new HttpRequestMessage(HttpMethod.Post, "users")
            {
                Content = JsonContent.Create(new
                {
                    username = user.Email,
                    email = user.Email,
                    firstName = user.FirstName,
                    lastName = user.LastName,
                    enabled = true,
                    emailVerified = false,
                    requiredActions = (string[])["UPDATE_PASSWORD"],
                    attributes = new Dictionary<string, string[]> { ["locale"] = [user.Locale] },
                }),
            },
            ct);
        if (sent.IsFailure)
        {
            return sent.Error;
        }

        using var response = sent.Value;
        switch (response.StatusCode)
        {
            case HttpStatusCode.Created when SubjectOf(response.Headers.Location) is { } subject:
                LogCreated(_logger, subject);
                return new ProviderUser(subject, Created: true);

            case HttpStatusCode.Created:
                LogUnexpected(_logger, Operations.CreateUser, (int)response.StatusCode);
                return IdentityErrors.IdentityProviderUnavailable;

            case HttpStatusCode.Conflict:
                return await FindByEmailAsync(user.Email, ct);

            default:
                return await RefusalAsync(Operations.CreateUser, subject: null, response, ct);
        }
    }

    // An earlier invitation that failed halfway left a user with this address: the invitation uses that user (ADR-0027).
    private async Task<Result<ProviderUser>> FindByEmailAsync(string email, CancellationToken ct)
    {
        var sent = await SendAsync(
            Operations.FindUser,
            () => new HttpRequestMessage(HttpMethod.Get, $"users?email={Uri.EscapeDataString(email)}&exact=true&briefRepresentation=true"),
            ct);
        if (sent.IsFailure)
        {
            return sent.Error;
        }

        using var response = sent.Value;
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return await RefusalAsync(Operations.FindUser, subject: null, response, ct);
        }

        KeycloakUser[]? users;
        try
        {
            users = await response.Content.ReadFromJsonAsync<KeycloakUser[]>(JsonSerializerOptions.Web, ct);
        }
        catch (JsonException)
        {
            users = null;
        }

        if (users is null)
        {
            LogUnexpected(_logger, Operations.FindUser, (int)response.StatusCode);
            return IdentityErrors.IdentityProviderUnavailable;
        }

        // Keycloak matched the address whatever its case, and keeps it in lowercase, non-ASCII letters included (Élodie as élodie),
        // which EmailAddress.Comparer would tell apart: this check only leaves out a user whose email is another address.
        var found = users
            .Where(found => found.Email is not null && string.Equals(found.Email, email, StringComparison.OrdinalIgnoreCase))
            .Select(found => found.Id)
            .ToList();
        if (found is [{ Length: > 0 and <= User.SubjectMaxLength } subject])
        {
            LogFound(_logger, subject);
            return new ProviderUser(subject, Created: false);
        }

        // The 409 came from a user whose username is this address while their email is another (an operator changed it):
        // SGC doesn't take that account, whose set-up email would go to the other address.
        LogNotFoundAfterConflict(_logger, found.Count);
        return IdentityErrors.IdentityProviderRefused;
    }

    // A call on one user that answers no content: 2xx is done, and anything else a failure.
    private async Task<Result> UserCallAsync(string operation, string subject, Func<HttpRequestMessage> request, CancellationToken ct)
    {
        var sent = await SendAsync(operation, request, ct);
        if (sent.IsFailure)
        {
            return sent.Error;
        }

        using var response = sent.Value;
        if (response.IsSuccessStatusCode)
        {
            LogDone(_logger, operation, subject);
            return Result.Success();
        }

        return await RefusalAsync(operation, subject, response, ct);
    }

    /// <summary>
    /// Sends the request <paramref name="request"/> builds with the service account's token, and returns the answer for the operation to read,
    /// unless it's one no operation reads (a refused client, a failure of Keycloak), which becomes <c>identity.provider.unavailable</c>.
    /// A 401 discards the token and sends once more with a new one: <paramref name="request"/> builds each attempt, since a request is sent once.
    /// </summary>
    private async Task<Result<HttpResponseMessage>> SendAsync(string operation, Func<HttpRequestMessage> request, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var token = await _token.GetAsync(ct);
            if (token.IsFailure)
            {
                return token.Error;
            }

            using var message = request();
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
            var response = await _http.TrySendAsync(message, _logger, operation, ct);
            if (response is null)
            {
                return IdentityErrors.IdentityProviderUnavailable;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 1)
            {
                response.Dispose();
                _token.Discard(token.Value);
                continue;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                LogClientRefused(_logger, operation, (int)response.StatusCode, _options.Value.Admin.ClientId!);
                response.Dispose();
                return IdentityErrors.IdentityProviderUnavailable;
            }

            if (KeycloakHttp.IsFailure(response.StatusCode))
            {
                var (_, key) = await KeycloakHttp.ReadErrorAsync(response, ct);
                LogFailed(_logger, operation, (int)response.StatusCode, key);
                response.Dispose();
                return IdentityErrors.IdentityProviderUnavailable;
            }

            return response;
        }
    }

    // An answer the operation doesn't expect: a user Keycloak doesn't have, data it refuses, or a status no call of this port gets.
    private async Task<Error> RefusalAsync(string operation, string? subject, HttpResponseMessage response, CancellationToken ct)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.NotFound when subject is not null:
                LogUserNotFound(_logger, operation, subject);
                return IdentityErrors.IdentityProviderUserNotFound;

            case HttpStatusCode.BadRequest:
                var (field, key) = await KeycloakHttp.ReadErrorAsync(response, ct);
                LogRefused(_logger, operation, subject, field, key);
                return IdentityErrors.IdentityProviderRefused;

            default:
                LogUnexpected(_logger, operation, (int)response.StatusCode);
                return IdentityErrors.IdentityProviderUnavailable;
        }
    }

    // What the search by address reads of each user: Keycloak sends more, which is ignored.
    private sealed record KeycloakUser(string? Id, string? Email);

    // The operations' names in the logs.
    private static class Operations
    {
        public const string CreateUser = "CreateUser";
        public const string FindUser = "FindUserByEmail";
        public const string SendSetUpEmail = "SendSetUpEmail";
        public const string EnableUser = "EnableUser";
        public const string DisableUser = "DisableUser";
        public const string EndSessions = "EndSessions";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Keycloak created the user {Subject}")]
    private static partial void LogCreated(ILogger logger, string subject);

    [LoggerMessage(Level = LogLevel.Information, Message = "Keycloak has a user with this address already, {Subject}: it's used as it is")]
    private static partial void LogFound(ILogger logger, string subject);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Keycloak refused a new user as a duplicate, but {Count} of its users has the address as its email: another user's username is the address")]
    private static partial void LogNotFoundAfterConflict(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Keycloak did {Operation} for the user {Subject}")]
    private static partial void LogDone(ILogger logger, string operation, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak has no user {Subject} for {Operation}")]
    private static partial void LogUserNotFound(ILogger logger, string operation, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak refused {Operation} for the user {Subject}: {Field} {ErrorKey}")]
    private static partial void LogRefused(ILogger logger, string operation, string? subject, string? field, string? errorKey);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Keycloak's Admin API refused {Operation} with {Status} to the client {ClientId}: check its secret, its client scope kc-admin-api, "
            + "and the role manage-users of realm-management, given to its service account and in its scope")]
    private static partial void LogClientRefused(ILogger logger, string operation, int status, string clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak's Admin API failed {Operation} with {Status} ({ErrorKey})")]
    private static partial void LogFailed(ILogger logger, string operation, int status, string? errorKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak's Admin API answered {Operation} with an unexpected {Status}")]
    private static partial void LogUnexpected(ILogger logger, string operation, int status);
}
