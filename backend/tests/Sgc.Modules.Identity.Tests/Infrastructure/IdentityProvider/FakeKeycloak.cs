using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;

namespace Sgc.Modules.Identity.Tests.Infrastructure.IdentityProvider;

/// <summary>
/// Keycloak as the adapter sees it over HTTP, for the unit tests: its token endpoint gives <c>token-1</c>, <c>token-2</c>… for 300 seconds,
/// and <see cref="Admin"/> answers each Admin API call. Every request is recorded with its body. The real Keycloak's answers are the
/// contract tests' (<c>IdentityProviderAdminTests</c>).
/// </summary>
internal sealed class FakeKeycloak : HttpMessageHandler
{
    public const string Authority = "https://id.example.test/realms/sgc";

    /// <summary>The Admin API's URL that <see cref="Authority"/> gives, below which <see cref="Request.AdminPath"/> is read.</summary>
    public const string AdminApi = "https://id.example.test/admin/realms/sgc/";

    private int _tokens;

    public FakeKeycloak() => Endpoints = KeycloakEndpoints.TryCreate(Authority, out var endpoints) ? endpoints : throw new InvalidOperationException();

    public KeycloakEndpoints Endpoints { get; }

    public ConcurrentQueue<Request> Requests { get; } = new();

    /// <summary>The token endpoint's answer to each request, given its number from 1.</summary>
    public Func<int, Task<HttpResponseMessage>> Token { get; set; } =
        number => Task.FromResult(Json(HttpStatusCode.OK, $$"""{"access_token":"token-{{number}}","expires_in":300,"token_type":"Bearer"}"""));

    /// <summary>The Admin API's answer to a request, 204 unless a test says otherwise.</summary>
    public Func<HttpRequestMessage, Task<HttpResponseMessage>> Admin { get; set; } = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));

    public int TokenRequests => Volatile.Read(ref _tokens);

    public IEnumerable<Request> AdminRequests => Requests.Where(request => request.Uri != Endpoints.TokenEndpoint);

    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>
    /// The adapter on this fake, as <c>AddIdentityProviderAdmin</c> builds it, with its own token cache unless one is given,
    /// and a deadline for each call of <paramref name="deadline"/>, 10 seconds unless a test says otherwise.
    /// </summary>
    public KeycloakIdentityProviderAdmin Adapter(ILogger<KeycloakIdentityProviderAdmin>? logger = null, KeycloakAdminToken? token = null, TimeSpan? deadline = null) =>
        new(
            new HttpClient(this, disposeHandler: false) { BaseAddress = Endpoints.AdminApi, Timeout = IdentityProviderAdminRegistration.Timeout },
            token ?? TokenCache(),
            Settings(),
            logger ?? new RecordingLogger<KeycloakIdentityProviderAdmin>(),
            deadline ?? IdentityProviderAdminRegistration.Timeout);

    public KeycloakAdminToken TokenCache(TimeProvider? clock = null, ILogger<KeycloakAdminToken>? logger = null, string clientSecret = "admin-secret") =>
        new(new Factory(this), Endpoints, Settings(clientSecret), clock ?? TimeProvider.System, logger ?? new RecordingLogger<KeycloakAdminToken>());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new Request(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        // As a real server's answer, it stops when the client gives up: HttpClient waits for its handler even after its timeout.
        return request.RequestUri == Endpoints.TokenEndpoint
            ? await Token(Interlocked.Increment(ref _tokens)).WaitAsync(cancellationToken)
            : await Admin(request).WaitAsync(cancellationToken);
    }

    private static IOptions<IdentityProviderOptions> Settings(string clientSecret = "admin-secret") =>
        Options.Create(new IdentityProviderOptions
        {
            Authority = Authority,
            ClientId = "sgc-web",
            ClientSecret = "web-secret",
            Admin = new IdentityProviderAdminOptions { ClientId = "sgc-admin-api", ClientSecret = clientSecret },
        });

    public sealed record Request(HttpMethod Method, Uri Uri, string? Authorization, string? Body)
    {
        /// <summary>The path and query below the Admin API, such as <c>users/42/logout</c>.</summary>
        public string AdminPath => Uri.AbsoluteUri.StartsWith(AdminApi, StringComparison.Ordinal) ? Uri.AbsoluteUri[AdminApi.Length..] : Uri.AbsoluteUri;
    }

    private sealed class Factory(FakeKeycloak keycloak) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(keycloak, disposeHandler: false) { Timeout = IdentityProviderAdminRegistration.Timeout };
    }
}

/// <summary>A clock that moves only when a test says so.</summary>
internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>Records what a class logs, for a test that checks it.</summary>
internal sealed class RecordingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception), exception));
}
