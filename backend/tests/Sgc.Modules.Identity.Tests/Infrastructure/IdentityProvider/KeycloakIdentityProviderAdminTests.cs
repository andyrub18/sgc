using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Tests.Infrastructure.IdentityProvider;

/// <summary>
/// What the adapter sends, and what each of Keycloak's answers becomes, against <see cref="FakeKeycloak"/>.
/// That the real Keycloak answers so is the contract tests' (<c>IdentityProviderAdminTests</c>, Sgc.IntegrationTests).
/// </summary>
public sealed class KeycloakIdentityProviderAdminTests
{
    private const string Subject = "6b3ecb02-1b5c-4eb8-8715-b4cc3a273d66";

    private static readonly NewProviderUser _marie = new("Marie.Joseph@Demo.Test", "Marie", "Joseph", "ht");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> CallsOnAUser => ["send", "enable", "disable", "end sessions"];

    [Fact]
    public async Task CreateOrFindUser_PostsTheUser_WithoutACredential_RequiredToChooseAPassword_AndReturnsTheIdOfLocation()
    {
        using var keycloak = new FakeKeycloak { Admin = _ => Task.FromResult(Created($"{FakeKeycloak.AdminApi}users/{Subject}")) };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal(new ProviderUser(Subject, Created: true), user.Value);
        var request = Assert.Single(keycloak.AdminRequests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("users", request.AdminPath);
        Assert.Equal("Bearer token-1", request.Authorization);
        var body = JsonDocument.Parse(request.Body!).RootElement;
        Assert.Equal(
            ["attributes", "email", "emailVerified", "enabled", "firstName", "lastName", "requiredActions", "username"],
            body.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Marie.Joseph@Demo.Test", body.GetProperty("username").GetString());
        Assert.Equal("Marie.Joseph@Demo.Test", body.GetProperty("email").GetString());
        Assert.Equal("Marie", body.GetProperty("firstName").GetString());
        Assert.Equal("Joseph", body.GetProperty("lastName").GetString());
        Assert.True(body.GetProperty("enabled").GetBoolean());
        Assert.False(body.GetProperty("emailVerified").GetBoolean());
        Assert.Equal("""["UPDATE_PASSWORD"]""", body.GetProperty("requiredActions").GetRawText());
        Assert.Equal("""{"locale":["ht"]}""", body.GetProperty("attributes").GetRawText());
    }

    // Keycloak builds Location on its public hostname when one is set, which may not be the URL SGC calls: only the path's end counts.
    [Fact]
    public async Task CreateOrFindUser_ReadsTheIdOfALocationOnAnotherHost()
    {
        using var keycloak = new FakeKeycloak { Admin = _ => Task.FromResult(Created($"https://login.example.test/admin/realms/sgc/users/{Subject}")) };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal(Subject, user.Value.Subject);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(FakeKeycloak.AdminApi + "users/")]
    [InlineData(FakeKeycloak.AdminApi + "users")]
    [InlineData(FakeKeycloak.AdminApi + "groups/abc")]
    [InlineData("users/abc", true)]
    public async Task CreateOrFindUser_CreatedWithoutAUsersIdInLocation_IsUnavailable(string? location, bool relative = false)
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = _ => Task.FromResult(location is null ? new HttpResponseMessage(HttpStatusCode.Created) : Created(location, relative)),
        };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal("identity.provider.unavailable", user.Error?.Code);
    }

    // ADR-0027: an earlier invitation that failed halfway left the user in Keycloak, and the invitation uses that user.
    [Fact]
    public async Task CreateOrFindUser_WhenKeycloakHasTheAddressAlready_FindsTheUserByIt_WhateverTheCase()
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = request => Task.FromResult(request.Method == HttpMethod.Post
                ? FakeKeycloak.Json(HttpStatusCode.Conflict, """{"errorMessage":"User exists with same email"}""")
                : FakeKeycloak.Json(HttpStatusCode.OK, $$"""[{"id":"{{Subject}}","username":"marie.joseph@demo.test","email":"marie.joseph@demo.test","enabled":true}]""")),
        };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal(new ProviderUser(Subject, Created: false), user.Value);
        var search = keycloak.AdminRequests.Last();
        Assert.Equal(HttpMethod.Get, search.Method);
        Assert.Equal("users?email=Marie.Joseph%40Demo.Test&exact=true&briefRepresentation=true", search.AdminPath);
    }

    // A 409 from a user whose username is the address while their email is another: their set-up email would go to that other address.
    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"id":"6b3ecb02-1b5c-4eb8-8715-b4cc3a273d66","email":"someone.else@demo.test"}]""")]
    [InlineData("""[{"id":"6b3ecb02-1b5c-4eb8-8715-b4cc3a273d66"}]""")]
    [InlineData("""[{"id":"","email":"marie.joseph@demo.test"}]""")]
    public async Task CreateOrFindUser_WhenTheConflictingUserHasNotThisEmail_IsRefused(string found)
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = request => Task.FromResult(request.Method == HttpMethod.Post
                ? new HttpResponseMessage(HttpStatusCode.Conflict)
                : FakeKeycloak.Json(HttpStatusCode.OK, found)),
        };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal("identity.provider.refused", user.Error?.Code);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task CreateOrFindUser_WhenTheSearchAnswersSomethingElseThanUsers_IsUnavailable(string found)
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = request => Task.FromResult(request.Method == HttpMethod.Post
                ? new HttpResponseMessage(HttpStatusCode.Conflict)
                : FakeKeycloak.Json(HttpStatusCode.OK, found)),
        };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal("identity.provider.unavailable", user.Error?.Code);
    }

    [Fact]
    public async Task SendSetUpEmail_AsksForTheTwoActions_ForTheWebClient_ForTheLifespanInSeconds()
    {
        using var keycloak = new FakeKeycloak();

        var sent = await keycloak.Adapter().SendSetUpEmailAsync(Subject, TimeSpan.FromDays(7), Ct);

        Assert.True(sent.IsSuccess);
        var request = Assert.Single(keycloak.AdminRequests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal($"users/{Subject}/execute-actions-email?client_id=sgc-web&lifespan=604800", request.AdminPath);
        Assert.Equal("""["VERIFY_EMAIL","UPDATE_PASSWORD"]""", request.Body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SetEnabled_SendsEnabledAlone(bool enabled)
    {
        using var keycloak = new FakeKeycloak();

        var set = await keycloak.Adapter().SetEnabledAsync(Subject, enabled, Ct);

        Assert.True(set.IsSuccess);
        var request = Assert.Single(keycloak.AdminRequests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal($"users/{Subject}", request.AdminPath);
        Assert.Equal(enabled ? """{"enabled":true}""" : """{"enabled":false}""", request.Body);
    }

    [Fact]
    public async Task EndSessions_PostsTheUsersLogout()
    {
        using var keycloak = new FakeKeycloak();

        var ended = await keycloak.Adapter().EndSessionsAsync(Subject, Ct);

        Assert.True(ended.IsSuccess);
        var request = Assert.Single(keycloak.AdminRequests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"users/{Subject}/logout", request.AdminPath);
    }

    [Fact]
    public async Task ASubject_IsEscapedInThePath()
    {
        using var keycloak = new FakeKeycloak();

        await keycloak.Adapter().EndSessionsAsync("a/b?c", Ct);

        Assert.Equal("users/a%2Fb%3Fc/logout", Assert.Single(keycloak.AdminRequests).AdminPath);
    }

    // The realm may have revoked the token, or rotated its keys: the call is made once more, with a new token.
    [Theory]
    [MemberData(nameof(CallsOnAUser))]
    public async Task A401_DiscardsTheToken_AndMakesTheCallOnceMoreWithANewOne(string call)
    {
        using var keycloak = new FakeKeycloak();
        keycloak.Admin = request => Task.FromResult(new HttpResponseMessage(
            request.Headers.Authorization?.Parameter == "token-1" ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent));

        var result = await CallAsync(keycloak.Adapter(), call);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Bearer token-1", "Bearer token-2"], keycloak.AdminRequests.Select(request => request.Authorization));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, 2)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    public async Task ARefusedClient_IsUnavailable_AndLoggedAsAnErrorThatSaysWhatToCheck(HttpStatusCode status, int attempts)
    {
        using var keycloak = new FakeKeycloak { Admin = _ => Task.FromResult(new HttpResponseMessage(status)) };
        var logger = new RecordingLogger<KeycloakIdentityProviderAdmin>();

        var result = await keycloak.Adapter(logger).EndSessionsAsync(Subject, Ct);

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
        Assert.Equal(attempts, keycloak.AdminRequests.Count());
        var entry = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains($"refused EndSessions with {(int)status} to the client sgc-admin-api", entry.Message, StringComparison.Ordinal);
        Assert.Contains("kc-admin-api", entry.Message, StringComparison.Ordinal);
        Assert.Contains("manage-users", entry.Message, StringComparison.Ordinal);
    }

    // An SMTP failure while Keycloak sends the set-up email is a 500.
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task AFailureOfKeycloak_IsUnavailable(HttpStatusCode status)
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = _ => Task.FromResult(FakeKeycloak.Json(status, """{"errorMessage":"Failed to send execute actions email: Error when attempting to send the email to the server."}""")),
        };

        foreach (var call in CallsOnAUser.Select(row => row.Data))
        {
            Assert.Equal("identity.provider.unavailable", (await CallAsync(keycloak.Adapter(), call)).Error?.Code);
        }

        Assert.Equal("identity.provider.unavailable", (await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct)).Error?.Code);
    }

    [Theory]
    [MemberData(nameof(CallsOnAUser))]
    public async Task A404OnAUser_IsUserNotFound(string call)
    {
        using var keycloak = new FakeKeycloak { Admin = _ => Task.FromResult(FakeKeycloak.Json(HttpStatusCode.NotFound, """{"error":"User not found"}""")) };

        var result = await CallAsync(keycloak.Adapter(), call);

        Assert.Equal("identity.provider.user_not_found", result.Error?.Code);
    }

    [Fact]
    public async Task A404OnTheUsers_IsUnavailable()
    {
        using var keycloak = new FakeKeycloak { Admin = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)) };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal("identity.provider.unavailable", user.Error?.Code);
    }

    // The log keeps Keycloak's field and key, never its params, which quote the value, nor a message that could hold one.
    [Fact]
    public async Task A400_IsRefused_AndTheLogKeepsTheFieldAndTheKeyAlone()
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = _ => Task.FromResult(FakeKeycloak.Json(
                HttpStatusCode.BadRequest, """{"field":"firstName","errorMessage":"error-invalid-length-too-long","params":["firstName","Marie-Joseph",255]}""")),
        };
        var logger = new RecordingLogger<KeycloakIdentityProviderAdmin>();

        var user = await keycloak.Adapter(logger).CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal("identity.provider.refused", user.Error?.Code);
        var entry = Assert.Single(logger.Entries);
        Assert.Contains("firstName error-invalid-length-too-long", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Marie-Joseph", entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"errorMessage":"User is disabled"}""", "User is disabled")]
    [InlineData("""{"errorMessage":"Invalid address: marie@demo.test"}""", null)]
    [InlineData("""{"field":"email\"x","errorMessage":"error-invalid-email"}""", "error-invalid-email")]
    public async Task A400sKey_IsLogged_OnlyWhenItIsPlainWords(string answer, string? logged)
    {
        using var keycloak = new FakeKeycloak { Admin = _ => Task.FromResult(FakeKeycloak.Json(HttpStatusCode.BadRequest, answer)) };
        var logger = new RecordingLogger<KeycloakIdentityProviderAdmin>();

        var sent = await keycloak.Adapter(logger).SendSetUpEmailAsync(Subject, TimeSpan.FromDays(7), Ct);

        Assert.Equal("identity.provider.refused", sent.Error?.Code);
        var entry = Assert.Single(logger.Entries);
        Assert.DoesNotContain("marie@demo.test", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("email\"x", entry.Message, StringComparison.Ordinal);
        if (logged is not null)
        {
            Assert.Contains(logged, entry.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AKeycloakThatCantBeReached_IsUnavailable()
    {
        using var keycloak = new FakeKeycloak { Admin = _ => throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused") };

        var result = await keycloak.Adapter().EndSessionsAsync(Subject, Ct);

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
    }

    [Fact]
    public async Task AKeycloakThatDoesntAnswerInTime_IsUnavailable()
    {
        using var keycloak = new FakeKeycloak();
        keycloak.Admin = async _ =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, Ct);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        };
        var logger = new RecordingLogger<KeycloakIdentityProviderAdmin>();

        var result = await keycloak.Adapter(logger, deadline: TimeSpan.FromMilliseconds(100)).EndSessionsAsync(Subject, Ct);

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("didn't answer EndSessions within 00:00:00.1", StringComparison.Ordinal));
    }

    // One deadline for the whole call: each request here is within it, and the two together aren't.
    [Fact]
    public async Task ACallWhoseRequestsTogetherOutlastItsDeadline_IsUnavailable()
    {
        using var keycloak = new FakeKeycloak();
        keycloak.Admin = async request =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(150), Ct);
            return request.Method == HttpMethod.Post
                ? new HttpResponseMessage(HttpStatusCode.Conflict)
                : FakeKeycloak.Json(HttpStatusCode.OK, $$"""[{"id":"{{Subject}}","email":"marie.joseph@demo.test"}]""");
        };
        var logger = new RecordingLogger<KeycloakIdentityProviderAdmin>();

        var user = await keycloak.Adapter(logger, deadline: TimeSpan.FromMilliseconds(250)).CreateOrFindUserAsync(_marie, Ct);

        Assert.Equal("identity.provider.unavailable", user.Error?.Code);
        Assert.Equal(2, keycloak.AdminRequests.Count());
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("didn't answer CreateUser within", StringComparison.Ordinal));
    }

    // The token's request goes on for other calls, within its own timeout; this call stops waiting at its deadline.
    [Fact]
    public async Task ATokenThatDoesntComeBeforeTheDeadline_IsUnavailable_AndNoCallIsMade()
    {
        using var stalling = new CancellationTokenSource();
        using var keycloak = new FakeKeycloak();
        keycloak.Token = async _ =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stalling.Token);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        };

        var result = await keycloak.Adapter(deadline: TimeSpan.FromMilliseconds(100)).EndSessionsAsync(Subject, Ct);
        await stalling.CancelAsync();

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
        Assert.Empty(keycloak.AdminRequests);
    }

    [Fact]
    public async Task ACanceledCall_Throws()
    {
        using var canceling = new CancellationTokenSource();
        using var keycloak = new FakeKeycloak();
        keycloak.Admin = async _ =>
        {
            await canceling.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, canceling.Token);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => keycloak.Adapter().EndSessionsAsync(Subject, canceling.Token));
    }

    [Fact]
    public async Task ATokenThatCantBeHad_IsUnavailable_AndNoCallIsMade()
    {
        using var keycloak = new FakeKeycloak { Token = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) };

        var result = await keycloak.Adapter().EndSessionsAsync(Subject, Ct);

        Assert.Equal("identity.provider.unavailable", result.Error?.Code);
        Assert.Empty(keycloak.AdminRequests);
    }

    // Keycloak keeps addresses in lowercase, non-ASCII letters included, and its search matched whatever the case.
    [Fact]
    public async Task CreateOrFindUser_FindsTheUserWhoseAddressKeycloakLowered_NonAsciiLettersIncluded()
    {
        using var keycloak = new FakeKeycloak
        {
            Admin = request => Task.FromResult(request.Method == HttpMethod.Post
                ? new HttpResponseMessage(HttpStatusCode.Conflict)
                : FakeKeycloak.Json(HttpStatusCode.OK, $$"""[{"id":"{{Subject}}","email":"élodie.étienne@demo.test"}]""")),
        };

        var user = await keycloak.Adapter().CreateOrFindUserAsync(new NewProviderUser("Élodie.Étienne@Demo.Test", "Élodie", "Étienne", "fr"), Ct);

        Assert.Equal(new ProviderUser(Subject, Created: false), user.Value);
    }

    private static async Task<Result> CallAsync(KeycloakIdentityProviderAdmin admin, string call) => call switch
    {
        "send" => await admin.SendSetUpEmailAsync(Subject, TimeSpan.FromDays(7), Ct),
        "enable" => await admin.SetEnabledAsync(Subject, enabled: true, Ct),
        "disable" => await admin.SetEnabledAsync(Subject, enabled: false, Ct),
        _ => await admin.EndSessionsAsync(Subject, Ct),
    };

    private static HttpResponseMessage Created(string location, bool relative = false)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Created);
        response.Headers.Location = new Uri(location, relative ? UriKind.Relative : UriKind.Absolute);
        return response;
    }
}
