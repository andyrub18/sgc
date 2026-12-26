using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Deactivation;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Kernel;
using static Sgc.IntegrationTests.Identity.DeactivationTests;
using static Sgc.IntegrationTests.Organization.AssignmentsTests;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The identity provider's account follows the user's status (Phase 1 task D5): <c>UserDeactivated</c>'s and <c>UserReactivated</c>'s handler,
/// whose messages may be handled in either order, more than once, or while the provider can't be reached (ADR-0010).
/// </summary>
public sealed class ProviderAccountTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static readonly DateTimeOffset _at = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WhenTheProviderCantBeReached_TheHandlerIsRetried_UntilTheAccountFollows()
    {
        // The first attempt can't disable the account, and the second can't end its sessions: each retry makes both calls again.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        var (disables, ends) = (0, 0);
        host.IdentityProvider.SetEnabledError = _ => Interlocked.Increment(ref disables) == 1 ? IdentityErrors.IdentityProviderUnavailable : null;
        host.IdentityProvider.EndSessionsError = _ => Interlocked.Increment(ref ends) == 1 ? IdentityErrors.IdentityProviderUnavailable : null;

        await DeactivateAsync(host, marie);

        Assert.Equal((3, 2), (host.IdentityProvider.SetEnabledCalls.Count, host.IdentityProvider.EndSessionsCalls.Count));
        Assert.Empty(await DeadLettersAsync(host));
    }

    [Fact]
    public async Task WhenTheProviderHasNoSuchAccount_TheMessageGoesToTheDeadLetters_WithoutRetries_AndTheUserStaysDeactivated()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");
        host.IdentityProvider.SetEnabledError = _ => IdentityErrors.IdentityProviderUserNotFound;

        await DeactivateAsync(host, marie);

        Assert.Single(host.IdentityProvider.SetEnabledCalls);
        Assert.Equal([(typeof(UserDeactivated).FullName, typeof(UnprocessableMessageException).FullName)], await DeadLettersAsync(host));
        using var again = await host.SendAsync(HttpMethod.Post, DeactivatePath(marie), TestUser.Admin());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task ADeactivationHandledAfterTheReactivationThatFollowedIt_LeavesTheAccountEnabled()
    {
        // Each event has its own queue and retries: the handler reads the status rather than trusting the event.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph");

        await HandleAsync(host, new UserDeactivated(marie, "Marie Joseph", UserStatus.Active, host.AdminId, _at));

        Assert.Equal([(await SubjectAsync(host, marie), true)], host.IdentityProvider.SetEnabledCalls);
        Assert.Empty(host.IdentityProvider.EndSessionsCalls);
    }

    [Fact]
    public async Task WhenTheStatusChangesDuringTheCall_TheHandlerCallsAgain_SoTheAccountEndsAsTheStatusSays()
    {
        // The reactivation's own handler may have called in between: this one's disabling came last, so it enables the account again.
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph", deactivated: true);
        var subject = await SubjectAsync(host, marie);
        host.IdentityProvider.WhenSettingEnabled = enabled => enabled ? Task.CompletedTask : SetStatusAsync(host, marie, "Active");

        await HandleAsync(host, new UserDeactivated(marie, "Marie Joseph", UserStatus.Active, host.AdminId, _at));

        Assert.Equal([(subject, false), (subject, true)], host.IdentityProvider.SetEnabledCalls);
    }

    [Fact]
    public async Task RunTwice_TheHandlerMakesTheSameCalls()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var marie = await UserAsync(host, "Marie Joseph", deactivated: true);
        var subject = await SubjectAsync(host, marie);
        var deactivated = new UserDeactivated(marie, "Marie Joseph", UserStatus.Active, host.AdminId, _at);

        await HandleAsync(host, deactivated);
        await HandleAsync(host, deactivated);

        Assert.Equal([(subject, false), (subject, false)], host.IdentityProvider.SetEnabledCalls);
        Assert.Equal([subject, subject], host.IdentityProvider.EndSessionsCalls);
    }

    [Fact]
    public async Task InAnotherTenant_TheUserIsMissing()
    {
        // The handler runs in the tenant of the scope that saved the event (ADR-0005): another tenant's user is out of its reach.
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        var marie = await UserAsync(demo, "Marie Joseph", deactivated: true);

        await Assert.ThrowsAsync<UnprocessableMessageException>(
            () => HandleAsync(acme, new UserDeactivated(marie, "Marie Joseph", UserStatus.Active, acme.AdminId, _at)));

        Assert.Empty(acme.IdentityProvider.SetEnabledCalls);
    }

    private static async Task DeactivateAsync(ApiHost host, UserId user) =>
        await host.TrackAsync(
            async () =>
            {
                using var response = await host.SendAsync(HttpMethod.Post, DeactivatePath(user), TestUser.Admin());
                Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            },
            expectFailures: true);

    // Runs the handler's logic in the Host's tenant, as Wolverine would for a message of that tenant.
    private static async Task HandleAsync(ApiHost host, UserDeactivated message)
    {
        await using var scope = host.CreateScope(host.TenantId);
        await scope.ServiceProvider.GetRequiredService<SyncProviderAccount>().HandleAsync(message, Ct);
    }

    private static Task SetStatusAsync(ApiHost host, UserId user, string status) =>
        PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = '{status}' WHERE id = '{user}'", Ct);

    private static Task<List<(string? MessageType, string? ExceptionType)>> DeadLettersAsync(ApiHost host) =>
        PostgresFixture.QueryAsync(
            host.Database.Superuser,
            $"SELECT message_type, exception_type FROM {MessagingRegistration.Schema}.wolverine_dead_letters",
            reader => ((string?)reader.GetString(0), (string?)reader.GetString(1)),
            Ct);
}
