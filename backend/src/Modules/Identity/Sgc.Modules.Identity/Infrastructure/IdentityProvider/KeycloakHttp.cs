using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Sgc.Modules.Identity.Infrastructure.IdentityProvider;

/// <summary>
/// What the token cache and the adapter share when they call Keycloak: one attempt, a failure to reach it logged and turned into <see langword="null"/>,
/// and the error key of an answer, the only part of Keycloak's body that SGC keeps (in its log).
/// </summary>
internal static partial class KeycloakHttp
{
    // Keycloak's answers are a few hundred bytes; a body larger than this isn't read for its error key.
    private const int MaxErrorBodyLength = 16 * 1024;

    /// <summary>
    /// Sends <paramref name="request"/> once, and returns Keycloak's answer, or <see langword="null"/> when it couldn't be reached or didn't answer
    /// within the client's timeout, which the log then says. The caller's cancellation still throws.
    /// </summary>
    public static async Task<HttpResponseMessage?> TrySendAsync(
        this HttpClient http, HttpRequestMessage request, ILogger logger, string operation, CancellationToken ct)
    {
        try
        {
            return await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (HttpRequestException exception)
        {
            // The exception's message names the host and the port, never the request's path or query.
            LogUnreachable(logger, operation, exception.HttpRequestError, exception);
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            LogTimedOut(logger, operation, http.Timeout);
            return null;
        }
    }

    /// <summary>
    /// The error key of a refusal and the field it concerns, such as <c>error-invalid-length-too-long</c> on <c>firstName</c>, an OAuth error code
    /// such as <c>unauthorized_client</c>, or one of Keycloak's fixed messages such as <c>User is disabled</c>. Never its <c>params</c>,
    /// which quote the value, nor any text that could hold one: a key or a field that isn't plain words is left out.
    /// </summary>
    public static async Task<(string? Field, string? Key)> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is not (> 0 and <= MaxErrorBodyLength))
        {
            return (null, null);
        }

        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (body.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var key = Plain(body.RootElement, "errorMessage") ?? Plain(body.RootElement, "error");
            return (Plain(body.RootElement, "field"), key);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    /// <summary>Whether <paramref name="status"/> means that Keycloak failed rather than refused: a server error, or too many requests.</summary>
    public static bool IsFailure(HttpStatusCode status) => (int)status >= 500 || status == HttpStatusCode.TooManyRequests;

    private static string? Plain(JsonElement body, string name) =>
        body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && PlainWords().IsMatch(text)
            ? text
            : null;

    // Letters, digits, spaces, dots, hyphens and underscores: no @, quotes or slashes, so no address, name or URL.
    [GeneratedRegex(@"^[A-Za-z0-9 ._-]{1,100}\z")]
    private static partial Regex PlainWords();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak couldn't be reached for {Operation} ({HttpRequestError})")]
    private static partial void LogUnreachable(ILogger logger, string operation, HttpRequestError httpRequestError, Exception exception);

    /// <summary>Logs that Keycloak didn't answer within a timeout: the HTTP client's, or a port call's deadline.</summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak didn't answer {Operation} within {Timeout}")]
    internal static partial void LogTimedOut(ILogger logger, string operation, TimeSpan timeout);
}
