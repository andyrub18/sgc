using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Shared.Infrastructure.Persistence;

namespace Sgc.Modules.Identity.Infrastructure;

/// <summary>
/// Adds the development realm's accounts to the development tenant as active users, before they ever sign in (Phase 1 task D1, ADR-0027):
/// a tenant's first users aren't invited by anyone. Each is keyed by the provider's issuer and the fixed id that the realm file gives the account,
/// so that its first sign-in finds it, and later tasks can give it roles (C7) and positions before then.
/// </summary>
/// <remarks>
/// <para>
/// The issuer is <c>IdentityProvider:Authority</c>: Keycloak names the realm in its tokens by the URL the Host reaches it on, which is that setting,
/// as long as Keycloak has no hostname of its own (no <c>KC_HOSTNAME</c>, as the AppHost runs it). If it gets one (ADR-0027's deploy follow-up),
/// the tokens' <c>iss</c> follows it: key the users on that issuer instead, or their first sign-in won't find them.
/// </para>
/// <para>
/// A user that already has the issuer and the subject is kept as it is, whatever its status, name or address. Nothing is raised, since nobody acts:
/// the user's first sign-in raises <c>UserSignedIn</c> as a first sign-in. <c>outsider@demo.test</c> is in the realm and not here: SGC never knows it.
/// </para>
/// </remarks>
internal sealed partial class DevelopmentUsersSeeder(
    IdentityDbContext db, IOptions<IdentityProviderOptions> provider, ILogger<DevelopmentUsersSeeder> logger)
    : IDevelopmentTenantSeeder
{
    /// <summary>
    /// The realm's accounts that SGC knows, with the ids and names that <c>deploy/keycloak/sgc-dev-realm.json</c> gives them
    /// (<c>DevRealmTests</c> checks that both agree).
    /// </summary>
    internal static IReadOnlyList<DevelopmentAccount> Accounts { get; } =
    [
        new("e2fa9f93-5e25-445e-9846-865267574955", "admin@demo.test", "Admin Démo"),
        new("9fe88cdb-9e58-4d5c-9b26-f0d93fa2b63a", "author@demo.test", "Auteur Démo"),
        new("866002c3-8a7f-4b73-99be-63377e50cd23", "reader@demo.test", "Lecteur Démo"),
    ];

    public async Task SeedAsync(CancellationToken ct)
    {
        // Checked at startup as an absolute URL (AddBffAuthentication). Keycloak's issuer never ends with a slash.
        var issuer = provider.Value.Authority?.TrimEnd('/')
            ?? throw new InvalidOperationException("IdentityProvider:Authority is not configured, so the development users have no issuer.");

        string[] subjects = [.. Accounts.Select(account => account.Subject)];
        var existing = await db.Users
            .Where(user => user.Issuer == issuer && subjects.Contains(user.Subject))
            .Select(user => user.Subject)
            .ToListAsync(ct);
        var missing = Accounts.Where(account => !existing.Contains(account.Subject)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        db.Users.AddRange(missing.Select(account => User.CreateActive(issuer, account.Subject, account.Email, account.Name)));
        await db.SaveChangesAsync(ct);
        LogSeeded(logger, missing.Count);
    }

    // A count, not the addresses: personal data never goes in a log, even a development account's.
    [LoggerMessage(Level = LogLevel.Information, Message = "Added {Count} development users")]
    private static partial void LogSeeded(ILogger logger, int count);
}

/// <summary>An account of the development realm that SGC knows.</summary>
/// <param name="Subject">Its fixed id in the realm file: the tokens' <c>sub</c>.</param>
/// <param name="Email">Its address, which is also its username.</param>
/// <param name="Name">Its first and last names, as the tokens' <c>name</c> gives them.</param>
internal sealed record DevelopmentAccount(string Subject, string Email, string Name);
