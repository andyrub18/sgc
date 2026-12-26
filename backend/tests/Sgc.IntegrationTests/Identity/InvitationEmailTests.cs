using Microsoft.Extensions.DependencyInjection;
using Npgsql;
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
/// to send it, for a user who is still invited, and Wolverine retries it while the provider can't be reached (ADR-0010). The user keeps the date the
/// email left (task D9), which <see cref="UsersTests"/> reads through the API.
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

        var ada = Assert.Single(await InvitedAsync(host));
        Assert.Equal([ada.Subject, ada.Subject], host.IdentityProvider.SendCalls.Select(call => call.Subject));
        Assert.NotNull((await DatesAsync(host, UserId.From(ada.Id))).EmailSentAt);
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

        // The user stays invited, without the email's date (D9): the administrator can send the invitation again once the account is fixed.
        var ada = Assert.Single(await InvitedAsync(host));
        Assert.Equal("Invited", ada.Status);
        var (requestedAt, emailSentAt) = await DatesAsync(host, UserId.From(ada.Id));
        Assert.NotNull(requestedAt);
        Assert.Null(emailSentAt);
    }

    // The email's date (D9)

    [Fact]
    public async Task AnEmailThatLeaves_SetsItsDate_AndSendingTheInvitationAgain_ClearsIt_UntilTheNextEmailLeaves()
    {
        var clock = new TestClock();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        var start = clock.GetUtcNow();
        var ada = await InviteAsync(host, "ada@example.test");
        var first = await DatesAsync(host, ada);
        Assert.InRange(first.RequestedAt!.Value, start.AddMinutes(-1), start.AddMinutes(1));
        Assert.InRange(first.EmailSentAt!.Value, start.AddMinutes(-1), start.AddMinutes(1));

        // Three days later, the provider has lost the account: the invitation is asked for again, and its email doesn't leave.
        clock.Advance(TimeSpan.FromDays(3));
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUserNotFound;
        await ResendAsync(host, ada, expectFailures: true);
        var failed = await DatesAsync(host, ada);
        Assert.InRange(failed.RequestedAt!.Value, start.AddDays(3).AddMinutes(-1), start.AddDays(3).AddMinutes(1));
        Assert.Null(failed.EmailSentAt);

        clock.Advance(TimeSpan.FromDays(1));
        host.IdentityProvider.SendError = _ => null;
        await ResendAsync(host, ada);
        var again = await DatesAsync(host, ada);
        Assert.InRange(again.RequestedAt!.Value, start.AddDays(4).AddMinutes(-1), start.AddDays(4).AddMinutes(1));
        Assert.InRange(again.EmailSentAt!.Value, start.AddDays(4).AddMinutes(-1), start.AddDays(4).AddMinutes(1));
        Assert.Equal(3, host.IdentityProvider.SendCalls.Count);
    }

    [Fact]
    public async Task RunAgain_AfterTheEmailLeft_TheHandlerSendsNoOther()
    {
        // A message delivered twice, or an earlier one that an operator replays from the dead letters (owner's decision, 2026-12-26).
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        var before = await DatesAsync(host, ada);

        await HandleAsync(host, new UserInvited(ada, "Ada Lovelace", host.AdminId, "fr", ExistingAccount: false, _at));
        await HandleAsync(host, new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at));

        Assert.Single(host.IdentityProvider.SendCalls);
        Assert.Equal(before, await DatesAsync(host, ada));
    }

    [Fact]
    public async Task WhenTheUserIsDeactivatedDuringTheCall_TheDateIsSaved_AndTheyStayDeactivated()
    {
        // The handler read the user before the call: recording the date must write nothing else.
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await ForgetEmailAsync(host, ada);
        host.IdentityProvider.WhenSending = () => SetStatusAsync(host, ada, "Deactivated");

        await HandleAsync(host, new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at));

        Assert.Equal("Deactivated", Assert.Single(await InvitedAsync(host)).Status);
        Assert.NotNull((await DatesAsync(host, ada)).EmailSentAt);
    }

    [Fact]
    public async Task WhenTheInvitationIsSentAgainDuringTheCall_TheFirstEmailsDateIsntRecorded_SoTheNewOneLeavesToo()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await ForgetEmailAsync(host, ada);
        var message = new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at);

        // What another request saves meanwhile, without its message, which the test handles itself below.
        host.IdentityProvider.WhenSending = () => PostgresFixture.ExecuteAsync(
            host.Database.Superuser,
            $"UPDATE identity.users SET invitation_requested_at = invitation_requested_at + interval '1 second', invitation_email_sent_at = NULL WHERE id = '{ada}'",
            Ct);
        await HandleAsync(host, message);
        Assert.Null((await DatesAsync(host, ada)).EmailSentAt);

        host.IdentityProvider.WhenSending = () => Task.CompletedTask;
        await HandleAsync(host, message);
        Assert.Equal(3, host.IdentityProvider.SendCalls.Count); // the invitation's, the first one and the new one
        Assert.NotNull((await DatesAsync(host, ada)).EmailSentAt);
    }

    [Fact]
    public async Task WhenTheLastEmailsDateIsSavedWhileTheInvitationIsSentAgain_TheNewEmailLeavesAllTheSame()
    {
        // The resend reads the user without a date, then its save waits for the row, which the last email's handler is writing.
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await ForgetEmailAsync(host, ada);
        await using var connection = new NpgsqlConnection(host.Database.Superuser);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using var write = new NpgsqlCommand($"UPDATE identity.users SET invitation_email_sent_at = now() WHERE id = '{ada}'", connection, transaction);
        await write.ExecuteNonQueryAsync(Ct);

        await host.TrackAsync(async () =>
        {
            var resend = host.SendAsync(HttpMethod.Post, ResendPath(ada), TestUser.Admin());
            await WaitForABlockedStatementAsync(host);
            await transaction.CommitAsync(Ct);
            using var response = await resend;
            Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        });

        Assert.Equal(2, host.IdentityProvider.SendCalls.Count); // the invitation's, then the new one
        var (requestedAt, emailSentAt) = await DatesAsync(host, ada);
        Assert.True(emailSentAt >= requestedAt, $"{emailSentAt} isn't the new email's date.");
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Deactivated")]
    public async Task ForAUserWhoIsntInvitedAnyMore_TheHandlerSendsNothing(string status)
    {
        // They signed in between the invitation and its email, or were deactivated, which withdraws the invitation.
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await ForgetEmailAsync(host, ada); // so that the status alone stops the handler
        await SetStatusAsync(host, ada, status);

        await HandleAsync(host, new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at));

        Assert.Single(host.IdentityProvider.SendCalls);
        Assert.Null((await DatesAsync(host, ada)).EmailSentAt);
    }

    [Fact]
    public async Task TheHandler_ThrowsForRetries_WhenTheProviderCantBeReached_OrRefuses_AndSendsToTheDeadLetters_WhenTheAccountOrTheUserIsMissing()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var ada = await InviteAsync(host, "ada@example.test");
        await ForgetEmailAsync(host, ada);
        var resent = new UserInvitationResent(ada, "Ada Lovelace", host.AdminId, _at);

        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUnavailable;
        await Assert.ThrowsAsync<InvalidOperationException>(() => HandleAsync(host, resent));
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderRefused;
        await Assert.ThrowsAsync<InvalidOperationException>(() => HandleAsync(host, resent));
        host.IdentityProvider.SendError = _ => IdentityErrors.IdentityProviderUserNotFound;
        await Assert.ThrowsAsync<UnprocessableMessageException>(() => HandleAsync(host, resent));
        Assert.Null((await DatesAsync(host, ada)).EmailSentAt);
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

    private static async Task ResendAsync(ApiHost host, UserId user, bool expectFailures = false) =>
        await host.TrackAsync(
            async () =>
            {
                using var response = await host.SendAsync(HttpMethod.Post, ResendPath(user), TestUser.Admin());
                Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
            },
            expectFailures);

    private static async Task<(DateTimeOffset? RequestedAt, DateTimeOffset? EmailSentAt)> DatesAsync(ApiHost host, UserId user) =>
        Assert.Single(await PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT invitation_requested_at, invitation_email_sent_at FROM identity.users WHERE id = '{user}'",
            reader => (
                reader.IsDBNull(0) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(0),
                reader.IsDBNull(1) ? (DateTimeOffset?)null : reader.GetFieldValue<DateTimeOffset>(1)),
            Ct));

    // Until a statement of the Host waits for a row that another transaction holds, or 10 seconds have passed.
    private static async Task WaitForABlockedStatementAsync(ApiHost host)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var waiting = Assert.Single(await PostgresFixture.QueryAsync(
                host.Database.Superuser,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'",
                reader => reader.GetInt64(0),
                Ct));
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }

        Assert.Fail("No statement waited for the user's row.");
    }

    // As if the user's email hadn't left, for a test that calls the handler itself.
    private static Task ForgetEmailAsync(ApiHost host, UserId user) =>
        PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET invitation_email_sent_at = NULL WHERE id = '{user}'", Ct);

    private static Task SetStatusAsync(ApiHost host, UserId user, string status) =>
        PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = '{status}' WHERE id = '{user}'", Ct);

    private static Task<List<(string? MessageType, string? ExceptionType)>> DeadLettersAsync(ApiHost host) =>
        PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT message_type, exception_type FROM {MessagingRegistration.Schema}.wolverine_dead_letters",
            reader => ((string?)reader.GetString(0), (string?)reader.GetString(1)),
            Ct);
}
