using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Contracts.Queries;
using Sgc.Modules.Identity.Features.Bff;
using Sgc.Modules.Identity.Features.Deactivation;
using Sgc.Modules.Identity.Features.Invitations;
using Sgc.Modules.Identity.Features.Preferences;
using Sgc.Modules.Identity.Features.SignIn;
using Sgc.Modules.Identity.Features.SignOut;
using Sgc.Modules.Identity.Features.Users;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Identity.Infrastructure.Authentication;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Security;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Identity;

/// <summary>
/// Entry point of the Identity module: sign-in through the backend-for-frontend (ADR-0006), users, invited by an administrator (ADR-0027), and their preferences.
/// This is the module's only public type besides its Contracts (ADR-0002).
/// </summary>
public static class IdentityModule
{
    /// <summary>
    /// The application name of Data Protection, which isolates SGC's protected data (ADR-0020). Data Protection would otherwise use the Host's folder,
    /// and instances deployed in different folders couldn't read each other's cookies. Never change it: every session cookie would become unreadable.
    /// It's the same in every environment, which separate key tables keep apart.
    /// </summary>
    internal const string DataProtectionApplicationName = "sgc";

    /// <summary>
    /// Registers the module's services, its persistence included:
    /// <list type="bullet">
    /// <item>Data Protection with its keys in Postgres (C8, ADR-0006, ADR-0020), so that sessions survive restarts and work across instances.
    /// Data Protection is configured here and nowhere else;</item>
    /// <item>the session cookie and OpenID Connect sign-in (D2, ADR-0006), with the <c>IdentityProvider</c> and <c>Bff</c> settings checked at startup;</item>
    /// <item>the identity provider's admin port, Keycloak's Admin API as the client <c>sgc-admin-api</c>, for the invitations
    /// (Phase 1 task D2, ADR-0027), with <c>IdentityProvider:Admin</c> checked at startup;</item>
    /// <item>the module's permissions in the catalog, with their reach (D5, ADR-0028). The Access module decides who holds them (Phase 1 task C7);</item>
    /// <item>users, signed in to the request's tenant if it invited them (D3, Phase 1 task D4), and their preferences.
    /// <c>GET /bff/user</c> also returns the tenant's branding, which it asks the Tenancy module for, and the user's permissions (D5);</item>
    /// <item>the users' management (<see cref="AddIdentityUsers"/>): invitations (Phase 1 task D3), deactivation and reactivation (D5),
    /// the users list and the lookup (D6), and <see cref="IIdentityQueries"/> for the other modules;</item>
    /// <item>in Development, the development realm's accounts as users of the development tenant, before they sign in (Phase 1 task D1).</item>
    /// </list>
    /// </summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddIdentityPersistence(configuration);
        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<IdentityDbContext>();
        services.AddBffAuthentication(configuration);
        services.AddIdentityProviderAdmin();

        services.AddPermissions(PermissionReach.EveryUser, IdentityPermissions.ManageOwnAccount);
        services.AddScoped<SignInUser>();
        services.AddScoped<SignOutUser>();
        services.AddIdentityUsers(configuration);

        // The development realm's accounts, as users of the development tenant before they sign in (Phase 1 task D1). Development only.
        services.AddDevelopmentTenantSeeder<DevelopmentUsersSeeder>();
        return services;
    }

    /// <summary>
    /// Registers the module's DbContext and development seeders, and nothing else: the migration service calls only this,
    /// so it never builds services meant for the Host.
    /// </summary>
    public static IServiceCollection AddIdentityPersistence(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDbContext<IdentityDbContext>(configuration, IdentityDbContext.Schema);

    /// <summary>
    /// Maps the module's HTTP endpoints: the backend-for-frontend's <c>/bff/login</c>, <c>/bff/logout</c> and <c>/bff/user</c>,
    /// the signed-in user's <c>/api/v1/me/preferences</c>, and the users' management (<see cref="MapIdentityUserEndpoints"/>).
    /// </summary>
    public static IEndpointRouteBuilder MapIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapBffEndpoints();
        endpoints.MapApiGroup("me").MapUpdatePreferences();
        endpoints.MapIdentityUserEndpoints();
        return endpoints;
    }

    /// <summary>
    /// Registers the users' management, which needs neither the session cookie nor OpenID Connect, so that a test host with its own authentication
    /// runs it too:
    /// <list type="bullet">
    /// <item>invitations, by hand and from a people file (Phase 1 tasks D3 and D7, ADR-0027), with <c>Identity:InvitationLifetime</c> checked at startup, and the handler that asks
    /// the identity provider's admin port, which the caller registers, to send the set-up email;</item>
    /// <item>deactivation and reactivation (Phase 1 task D5), and the handler that makes the provider's account follow. They ask the Access module's
    /// <c>IAccessQueries</c>, which <c>AddAccessModule</c> registers, for the tenant's last administrator (ADR-0028);</item>
    /// <item>the users list, a user and the lookup (Phase 1 task D6). They ask the Organization module's <c>IOrganizationQueries</c>, which
    /// <c>AddOrganizationModule</c> registers, for the users' positions;</item>
    /// <item>the permissions to manage and to read users, which only Tenant scope gives, and the one to look them up, which every user holds (ADR-0028);</item>
    /// <item>the module's request validators;</item>
    /// <item><see cref="IIdentityQueries"/>, for the other modules: the session's user id (E3), a user's display name (F2b), and their status.</item>
    /// </list>
    /// </summary>
    internal static IServiceCollection AddIdentityUsers(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<InvitationOptions>()
            .Bind(configuration.GetSection(InvitationOptions.SectionName))
            .Validate(
                options => options.InvitationLifetime >= TimeSpan.FromSeconds(1) && options.InvitationLifetime <= InvitationOptions.MaxLifetime,
                "Identity:InvitationLifetime must be at least 1 second, and at most 2147483647 seconds, as Keycloak takes it.")
            .ValidateOnStart();

        services.AddPermissions(PermissionReach.Tenant, IdentityPermissions.ManageUsers, IdentityPermissions.ReadUsers);
        services.AddPermissions(PermissionReach.EveryUser, IdentityPermissions.LookUpUsers);
        services.AddScoped<UserInvitations>();
        services.AddScoped<SendInvitationEmail>();
        services.AddScoped<SyncProviderAccount>();
        services.AddScoped<IIdentityQueries, IdentityQueries>();
        services.AddRequestValidators(typeof(IdentityModule).Assembly);
        services.AddMessageHandlers(typeof(IdentityModule).Assembly);
        return services;
    }

    /// <summary>
    /// Maps the users' management under <c>/api/v1/users</c>: <c>POST /invitations</c> and <c>POST /{id}/invitation/resend</c> (Phase 1 task D3),
    /// <c>POST /invitations/import</c> (D7), <c>POST /{id}/deactivate</c> and <c>POST /{id}/reactivate</c> (D5), <c>GET /</c>, <c>GET /{id}</c> and <c>GET /lookup</c> (D6).
    /// </summary>
    internal static IEndpointRouteBuilder MapIdentityUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapApiGroup("users")
            .MapListUsers().MapLookUpUsers().MapGetUser()
            .MapInviteUser().MapImportInvitations().MapResendInvitation()
            .MapDeactivateUser().MapReactivateUser();
        return endpoints;
    }
}
