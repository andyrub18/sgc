using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.SignIn;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// A sign-in SGC refuses ends the account's sessions at the identity provider (Phase 1 task D4, owner's decision, 2026-12-21), through the admin port,
/// here in memory: so that another account can sign in from the same browser, without the ID token reaching it (ADR-0021).
/// <see cref="UserSignInTests"/> shows it against Keycloak, whose sign-in page comes back after a refusal.
/// </summary>
public sealed class SignInRefusalTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private static readonly DateTimeOffset _at = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARefusedSignIn_EndsTheAccountsSessionsAtTheProvider_AndAnAcceptedOneDoesnt()
    {
        await using var host = await StartHostAsync();
        var active = await AddUserAsync(host, "active");
        var deactivated = await AddUserAsync(host, "deactivated");
        await PostgresFixture.ExecuteAsync(host.Database.Superuser, $"UPDATE identity.users SET status = 'Deactivated' WHERE id = '{deactivated.Id}'", Ct);

        Assert.Equal(IdentityErrors.UserNotInvited, (await SignInAsync(host, "unknown")).Error);
        Assert.Equal(IdentityErrors.UserDeactivated, (await SignInAsync(host, "deactivated")).Error);
        Assert.Equal(active.Id, (await SignInAsync(host, "active")).Value.UserId);

        Assert.Equal(["unknown", "deactivated"], host.IdentityProvider.EndSessionsCalls);
    }

    // The refusal stands, and the log says why the same account will be signed in at the provider's next attempt.
    [Fact]
    public async Task WhenTheProviderCantEndTheSessions_TheSignInIsRefusedAnyway_AndTheLogSaysSo()
    {
        var logs = new LogRecorder();
        await using var host = await StartHostAsync(logs);
        host.IdentityProvider.EndSessionsError = _ => IdentityErrors.IdentityProviderUnavailable;

        var refused = await SignInAsync(host, "unknown");

        Assert.Equal(IdentityErrors.UserNotInvited, refused.Error);
        var entries = logs.Entries.Where(entry => entry.Category == typeof(SignInUser).FullName).Select(entry => (entry.Level, entry.Message)).ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry => Assert.Equal(LogLevel.Warning, entry.Level));
        Assert.Contains("unknown", entries[1].Message, StringComparison.Ordinal);
        Assert.Contains(IdentityErrors.IdentityProviderUnavailable.Code, entries[1].Message, StringComparison.Ordinal);
    }

    private static Task<ApiHost> StartHostAsync(RolesDatabase roles, LogRecorder? logs) =>
        ApiHost.StartAsync(roles, new ApiHostOptions
        {
            ConfigureServices = services =>
            {
                // The sign-in that AddIdentityModule registers with the OpenID Connect handler, which ApiHost doesn't add.
                services.AddScoped<SignInUser>();
                if (logs is not null)
                {
                    services.AddSingleton<ILoggerProvider>(logs);
                }
            },
        });

    private static async Task<Result<SignedInUser>> SignInAsync(ApiHost host, string subject)
    {
        await using var scope = host.CreateScope(host.TenantId);
        return await scope.ServiceProvider.GetRequiredService<SignInUser>().HandleAsync(ApiHost.Issuer, subject, email: null, name: "Ada Lovelace", Ct);
    }

    private static async Task<User> AddUserAsync(ApiHost host, string subject)
    {
        var user = User.CreateActive(ApiHost.Issuer, subject, email: null, name: "Ada Lovelace");
        await using var scope = host.CreateScope(host.TenantId);
        var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        identity.Users.Add(user);
        await identity.SaveChangesAsync(Ct);
        return user;
    }

    private Task<ApiHost> StartHostAsync(LogRecorder? logs = null) => StartHostAsync(roles, logs);
}
