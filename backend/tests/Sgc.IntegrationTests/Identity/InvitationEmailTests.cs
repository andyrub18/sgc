using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Invitations;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.InvitationsTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The invitation's email (Phase 1 task D3, ADR-0027, step 4): <c>UserInvited</c>'s and <c>UserInvitationResent</c>'s handler asks the identity provider
/// to send it, for a user who is still invited, and Wolverine retries it while the provider can't be reached (ADR-0010).
/// </summary>
public sealed class InvitationEmailTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static readonly DateTimeOffset _at = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WhenTheProviderCantBeReached_TheHandlerIsRetried_UntilTheEmailGoesOut()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var attempts = 0;
        host.IdentityProvider.SendError = _ => Interlocked.Increment(ref attempts) == 1 ? IdentityErrors.IdentityProviderUnavailable : null;

        // Wolverine retries in place after 100 ms (ADR-0010): the tracked session waits for it, and lists no exception it recovered from.
        await host.TrackAsync(
            async () =>
            {
                using var response = await host.SendAsync(
                    HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada@example.test", firstName = "Ada", lastName = "Lovelace" });
                Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
            },
            expectFailures: true);

        var subject = Assert.Single(await InvitedAsync(host)).Subject;
        Assert.Equal([subject, subject], host.IdentityProvider.SendCalls.Select(call => call.Subject));
        Assert.Empty(await DeadLettersAsync(host));
    }

    [Fact]
    public async Task WhenTheProviderRefusesAnAccountItHasntEnabledYet_TheHandlerIsRetried_UntilTheEmailGoesOut()
    {
        // Phase 1 task D5: the invitation is sent again just after a reactivation, before the handler that enables the account got through.
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        var attempts = 0;
        host.IdentityProvider.SendError = _ => Interlocked.Increment(ref attempts) == 1 ? IdentityErrors.IdentityProviderRefused : null;

        await host.TrackAsync(
            async () =>
            {
                using var response = await host.SendAsync(HttpMethod.Post, ResendPath(ada), TestUser.Admin());
                Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
            },
            expectFailures: true);

        Assert.Equal(3, host.IdentityProvider.SendCalls.Count); // the invitation's, then the refused one and its retry
        Assert.Empty(await DeadLettersAsync(host));
    }

    [Fact]
    public async Task WhenTheProviderHasNoSuchAccount_TheMessageGoesToTheDeadLetters_WithoutRetries()
    {
        // An operator removed the account: every attempt would fail the same way.
        await using var host = await ApiHost.StartAsync(roles);
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUserNotFound;

        var session = await host.TrackAsync(
            async () =>
            {
                using var response = await host.SendAsync(
                    HttpMethod.Post, Invitations, TestUser.Admin(), new { email = "ada@example.test", firstName = "Ada", lastName = "Lovelace" });
                Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
            },
            expectFailures: true);

        Assert.Single(host.IdentityProvider.SendCalls);
        Assert.Single(session.AllExceptions(), error => error is UnprocessableMessageException);
        Assert.Equal([(typeof(UserInvited).FullName, typeof(UnprocessableMessageException).FullName)], await DeadLettersAsync(host));

        // The user stays invited: the administrator can send the invitation again once the account is fixed.
        Assert.Equal("Invited", Assert.Single(await InvitedAsync(host)).Status);
    }

    [Fact]
    public async Task RunTwice_TheHandlerSendsTwice_EachEmailWithItsOwnLink()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        var subject = Assert.Single(await InvitedAsync(host)).Subject;
        var invited = new UserInvited(ada, "Ada Lovelace", host.AdminId, "fr", ExistingAccount: false, _at);

        await HandleAsync(host, invited);
        await HandleAsync(host, invited);

        Assert.Equal([subject, subject, subject], host.IdentityProvider.SendCalls.Select(call => call.Subject));
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Deactivated")]
    public async Task ForAUserWhoIsntInvitedAnyMore_TheHandlerSendsNothing(string status)
    {
        // They signed in between the invitation and its email, or were deactivated, which withdraws the invitation.
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = '{status}' WHERE id = '{ada}'", Ct);

        await HandleAsync(host, new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at));

        Assert.Single(host.IdentityProvider.SendCalls);
    }

    [Fact]
    public async Task TheHandler_ThrowsForRetries_WhenTheProviderCantBeReached_OrRefuses_AndSendsToTheDeadLetters_WhenTheAccountOrTheUserIsMissing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        var resent = new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at);

        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUnavailable;
        await Assert.ThrowsAsync<InvalidOperationException>(() => HandleAsync(host, resent));
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderRefused;
        await Assert.ThrowsAsync<InvalidOperationException>(() => HandleAsync(host, resent));
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUserNotFound;
        await Assert.ThrowsAsync<UnprocessableMessageException>(() => HandleAsync(host, resent));
        host.IdentityProvider.SendError = _ => null;
        await Assert.ThrowsAsync<UnprocessableMessageException>(() => HandleAsync(host, new UserInvitationResent(UserId.New(), "Personne", host.AdminId, _at)));
    }

    [Fact]
    public async Task InAnotherTenant_TheUserIsMissing()
    {
        // The handler runs in the tenant of the scope that saved the event (ADR-0005): another tenant's user is out of its reach.
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var ada = await InviteAsync(demo, "ada@example.test");

        await Assert.ThrowsAsync<UnprocessableMessageException>(() => HandleAsync(acme, new UserInvitationResent(ada, "Ada Lovelace", acme.AdminId, _at)));
        Assert.Empty(acme.IdentityProvider.SendCalls);
    }

    // Runs the handler's logic in the Host's tenant, as Wolverine would for a message of that tenant.
    private static async Task HandleAsync(ApiHost host, UserInvited message)
    {
        await using var scope = host.CreateScope(host.TenantId);
        await scope.ServiceProvider.GetRequiredService<SendInvitationEmail>().HandleAsync(message, Ct);
    }

    private static async Task HandleAsync(ApiHost host, UserInvitationResent message)
    {
        await using var scope = host.CreateScope(host.TenantId);
        await scope.ServiceProvider.GetRequiredService<SendInvitationEmail>().HandleAsync(message, Ct);
    }

    private static Task<List<(string? MessageType, string? ExceptionType)>> DeadLettersAsync(ApiHost host) =>
        PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT message_type, exception_type FROM {MessagingRegistration.Schema}.wolverine_dead_letters",
            reader => ((string?)reader.GetString(0), (string?)reader.GetString(1)),
            Ct);
}
