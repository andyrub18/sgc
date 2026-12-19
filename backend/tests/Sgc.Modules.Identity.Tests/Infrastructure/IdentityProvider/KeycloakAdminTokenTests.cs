using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;

namespace Sgc.Modules.Identity.Tests.Infrastructure.IdentityProvider;

public sealed class KeycloakAdminTokenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetAsync_AsksForOneToken_ForAllTheCallsWhileItLasts()
    {
        using var keycloak = new FakeKeycloak();
        var cache = keycloak.TokenCache(new ManualClock());

        var first = await cache.GetAsync(Ct);
        var second = await cache.GetAsync(Ct);

        Assert.Equal("token-1", first.Value);
        Assert.Equal("token-1", second.Value);
        Assert.Equal(1, keycloak.TokenRequests);
    }

    // RFC 6749 section 2.3.1: the client credentials grant, with the client's id and secret form-encoded, then joined and encoded in base64.
    [Fact]
    public async Task GetAsync_AsksTheTokenEndpoint_WithTheClientCredentialsGrant_AndTheCredentialsInABasicHeader()
    {
        using var keycloak = new FakeKeycloak();
        var cache = keycloak.TokenCache(clientSecret: "a b:c+d");

        await cache.GetAsync(Ct);

        var request = Assert.Single(keycloak.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(keycloak.Endpoints.TokenEndpoint, request.Uri);
        Assert.Equal("grant_type=client_credentials", request.Body);
        Assert.Equal($"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes("sgc-admin-api:a+b%3Ac%2Bd"))}", request.Authorization);
    }

    [Fact]
    public async Task GetAsync_AsksForANewToken_ThirtySecondsBeforeTheOldOneExpires()
    {
        using var keycloak = new FakeKeycloak();
        var clock = new ManualClock();
        var cache = keycloak.TokenCache(clock);
        await cache.GetAsync(Ct);

        clock.Advance(TimeSpan.FromSeconds(269));
        var before = await cache.GetAsync(Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        var at = await cache.GetAsync(Ct);

        Assert.Equal("token-1", before.Value);
        Assert.Equal("token-2", at.Value);
    }

    [Fact]
    public async Task GetAsync_RenewsATokenThatLivesLessThanAMinute_HalfwayThroughItsLife()
    {
        using var keycloak = new FakeKeycloak
        {
            Token = number => Task.FromResult(FakeKeycloak.Json(HttpStatusCode.OK, $$"""{"access_token":"token-{{number}}","expires_in":40}""")),
        };
        var clock = new ManualClock();
        var cache = keycloak.TokenCache(clock);
        await cache.GetAsync(Ct);

        clock.Advance(TimeSpan.FromSeconds(19));
        var before = await cache.GetAsync(Ct);
        clock.Advance(TimeSpan.FromSeconds(1));
        var at = await cache.GetAsync(Ct);

        Assert.Equal("token-1", before.Value);
        Assert.Equal("token-2", at.Value);
    }

    [Fact]
    public async Task GetAsync_CalledByManyAtOnce_AsksForOneToken()
    {
        var answer = new TaskCompletionSource();
        using var keycloak = new FakeKeycloak();
        var asking = keycloak.Token;
        keycloak.Token = async number =>
        {
            await answer.Task;
            return await asking(number);
        };
        var cache = keycloak.TokenCache();

        var calls = Enumerable.Range(0, 10).Select(_ => cache.GetAsync(Ct)).ToList();
        answer.SetResult();
        var tokens = await Task.WhenAll(calls);

        Assert.All(tokens, token => Assert.Equal("token-1", token.Value));
        Assert.Equal(1, keycloak.TokenRequests);
    }

    // During an outage, the calls waiting for a request share its failure, rather than each asking in turn and waiting a timeout each.
    [Fact]
    public async Task GetAsync_CalledByManyAtOnce_WhenTheRequestFails_FailsThemAll_AndTheNextCallAsksAgain()
    {
        var answer = new TaskCompletionSource();
        using var keycloak = new FakeKeycloak();
        keycloak.Token = async _ =>
        {
            await answer.Task;
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        };
        var cache = keycloak.TokenCache();

        var calls = Enumerable.Range(0, 10).Select(_ => cache.GetAsync(Ct)).ToList();
        answer.SetResult();
        var tokens = await Task.WhenAll(calls);
        var next = await cache.GetAsync(Ct);

        Assert.All(tokens, token => Assert.Equal("identity.provider.unavailable", token.Error?.Code));
        Assert.Equal("identity.provider.unavailable", next.Error?.Code);
        Assert.Equal(2, keycloak.TokenRequests);
    }

    // The request belongs to no call: the one that started it may give up, and the others still get its token.
    [Fact]
    public async Task GetAsync_StopsWaitingWhenItsCallerCancels_AndTheRequestGoesOnForTheOthers()
    {
        var answer = new TaskCompletionSource();
        using var keycloak = new FakeKeycloak();
        var asking = keycloak.Token;
        keycloak.Token = async number =>
        {
            await answer.Task;
            return await asking(number);
        };
        var cache = keycloak.TokenCache();
        using var canceling = new CancellationTokenSource();

        var first = cache.GetAsync(canceling.Token);
        var second = cache.GetAsync(Ct);
        await canceling.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        answer.SetResult();

        Assert.Equal("token-1", (await second).Value);
        Assert.Equal(1, keycloak.TokenRequests);
    }

    [Fact]
    public async Task Discard_ForgetsTheTokenItNames_AndKeepsANewerOne()
    {
        using var keycloak = new FakeKeycloak();
        var cache = keycloak.TokenCache(new ManualClock());
        await cache.GetAsync(Ct);

        cache.Discard("token-0");
        var kept = await cache.GetAsync(Ct);
        cache.Discard("token-1");
        var renewed = await cache.GetAsync(Ct);

        Assert.Equal("token-1", kept.Value);
        Assert.Equal("token-2", renewed.Value);
    }

    [Fact]
    public async Task RefusedCredentials_AreUnavailable_LoggedAsAnErrorThatSaysWhatToCheck_AndAskedAgainAtTheNextCall()
    {
        using var keycloak = new FakeKeycloak
        {
            Token = _ => Task.FromResult(FakeKeycloak.Json(
                HttpStatusCode.Unauthorized, """{"error":"unauthorized_client","error_description":"Invalid client or Invalid client credentials"}""")),
        };
        var logger = new RecordingLogger<KeycloakAdminToken>();
        var cache = keycloak.TokenCache(logger: logger);

        var first = await cache.GetAsync(Ct);
        var second = await cache.GetAsync(Ct);

        Assert.Equal("identity.provider.unavailable", first.Error?.Code);
        Assert.Equal("identity.provider.unavailable", second.Error?.Code);
        Assert.Equal(2, keycloak.TokenRequests);
        var errors = logger.Entries.Where(entry => entry.Level == LogLevel.Error).ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, entry =>
        {
            Assert.Contains("sgc-admin-api (401, unauthorized_client)", entry.Message, StringComparison.Ordinal);
            Assert.Contains("IdentityProvider:Admin:ClientSecret", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("admin-secret", entry.Message, StringComparison.Ordinal);
        });
    }

    public static TheoryData<HttpStatusCode, string> Unusable => new()
    {
        { HttpStatusCode.OK, """{"token_type":"Bearer","expires_in":300}""" },
        { HttpStatusCode.OK, """{"access_token":"","expires_in":300}""" },
        { HttpStatusCode.OK, """{"access_token":"token","expires_in":0}""" },
        { HttpStatusCode.OK, """{"access_token":"token"}""" },
        { HttpStatusCode.OK, """{"access_token":"token","expires_in":"300"}""" },
        { HttpStatusCode.OK, "[]" },
        { HttpStatusCode.OK, "not json" },
        { HttpStatusCode.InternalServerError, """{"error":"unknown_error"}""" },
        { HttpStatusCode.ServiceUnavailable, "" },
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task AnAnswerWithoutAUsableToken_IsUnavailable(HttpStatusCode status, string body)
    {
        using var keycloak = new FakeKeycloak { Token = _ => Task.FromResult(FakeKeycloak.Json(status, body)) };
        var cache = keycloak.TokenCache();

        var token = await cache.GetAsync(Ct);

        Assert.Equal("identity.provider.unavailable", token.Error?.Code);
    }

    [Fact]
    public async Task AKeycloakThatCantBeReached_IsUnavailable()
    {
        using var keycloak = new FakeKeycloak { Token = _ => throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused (id.example.test:443)") };
        var logger = new RecordingLogger<KeycloakAdminToken>();
        var cache = keycloak.TokenCache(logger: logger);

        var token = await cache.GetAsync(Ct);

        Assert.Equal("identity.provider.unavailable", token.Error?.Code);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("GetToken (ConnectionError)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACanceledCall_Throws()
    {
        using var keycloak = new FakeKeycloak();
        var cache = keycloak.TokenCache();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetAsync(new CancellationToken(canceled: true)));
    }
}
