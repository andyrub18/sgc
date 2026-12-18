using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Endpoint permissions (ADR-0007, task D4): <see cref="RequirePermission{TBuilder}"/> on every endpoint, checked by the authorization middleware
/// against the registered <see cref="IPermissionResolver"/>, and the <see cref="PermissionCatalog"/> that modules fill (task D5).
/// </summary>
public static partial class PermissionAuthorization
{
    /// <summary>
    /// Requires a signed-in user who holds <paramref name="permission"/>. Without a session the request gets 401 (<c>http.unauthorized</c>),
    /// and without the permission 403 (<c>authorization.permission_missing</c>), before the endpoint's filters and handler run.
    /// </summary>
    /// <remarks>
    /// It's authorization metadata, not an endpoint filter (C4): the authorization middleware checks it before the API group's CSRF and validation filters,
    /// so a caller without the permission never gets a 400 with field codes. The check is coarse: the permission in any scope.
    /// A handler checks a resource's scope through <see cref="ResourceAuthorization.AuthorizeOnUnitAsync"/> (ADR-0007).
    /// </remarks>
    /// <param name="builder">An endpoint, or a group: every endpoint in it then requires the permission.</param>
    /// <param name="permission">A permission constant from a module's Contracts, <c>&lt;module&gt;.&lt;resource&gt;.&lt;action&gt;</c> in lowercase,
    /// such as <c>tenancy.branding.manage</c>.</param>
    /// <exception cref="ArgumentException">The permission isn't lowercase segments separated by dots.</exception>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ThrowIfNotAPermission(permission, nameof(permission));

        var policy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission))
            .Build();

        return builder.RequireAuthorization(policy);
    }

    /// <summary>
    /// Registers authorization with the permission check: <typeparamref name="TResolver"/>, once per request, with <see cref="IPermissionResolver"/>
    /// forwarded to it, the 403 with its own code for a missing permission, and the <see cref="PermissionCatalog"/>.
    /// Register it once, in the module that owns permissions: the Access module (Phase 1 task C7).
    /// </summary>
    /// <remarks>
    /// One instance serves the whole request, whichever of the two types it's asked for: what it read for the endpoint's check,
    /// a resource check in the handler reads again for free (C5, C6).
    /// </remarks>
    /// <exception cref="InvalidOperationException">A resolver is already registered. Otherwise the last one would win without a word,
    /// and a test's resolver could stay in force beside the module's.</exception>
    public static IServiceCollection AddPermissionAuthorization<TResolver>(this IServiceCollection services)
        where TResolver : class, IPermissionResolver
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(service => service.ServiceType == typeof(IPermissionResolver)))
        {
            // The resolver's own registration names it: IPermissionResolver's forwards to it.
            var registered = services.Select(service => service.ImplementationType).FirstOrDefault(type => type?.IsAssignableTo(typeof(IPermissionResolver)) == true);
            throw new InvalidOperationException(
                $"An IPermissionResolver is already registered ({registered?.Name ?? "a factory or an instance"}): register only one.");
        }

        services.AddAuthorization();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionAuthorizationHandler>());
        services.Replace(ServiceDescriptor.Singleton<IAuthorizationMiddlewareResultHandler, PermissionDeniedResultHandler>());
        services.AddScoped<TResolver>();
        services.AddScoped<IPermissionResolver>(provider => provider.GetRequiredService<TResolver>());
        AddPermissionCatalog(services);
        return services;
    }

    /// <summary>
    /// Adds a module's permissions to the <see cref="PermissionCatalog"/> (ADR-0007, task D5), each with its <paramref name="reach"/> (ADR-0028):
    /// every constant of its <c>&lt;Name&gt;Permissions</c> class, in one call per reach. Call it in the module's <c>Add&lt;Name&gt;Module</c>.
    /// </summary>
    /// <remarks>
    /// The reach comes first and has no default, so a registration without one doesn't compile. A name's first segment is the module that owns it.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="reach">What the permissions' resources belong to, and so how a user holds them.</param>
    /// <param name="permissions">The permissions' names, such as <c>tenancy.branding.manage</c>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reach"/> isn't one of <see cref="PermissionReach"/>'s values, such as a literal <c>0</c>.</exception>
    /// <exception cref="ArgumentException">A name isn't lowercase segments separated by dots, as <see cref="RequirePermission{TBuilder}"/> requires.</exception>
    /// <exception cref="InvalidOperationException">A name is already in the catalog, whatever its reach: each permission belongs to one module, which registers it once.</exception>
    public static IServiceCollection AddPermissions(this IServiceCollection services, PermissionReach reach, params IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(permissions);

        // C# converts a literal 0 to any enum, so AddPermissions(0, …) compiles. 0 names no reach: accepted, it would be a default after all.
        if (!Enum.IsDefined(reach))
        {
            throw new ArgumentOutOfRangeException(nameof(reach), reach, "Name the permissions' reach: OrgUnit, Tenant or EveryUser (ADR-0028).");
        }

        var registered = services
            .Select(service => service.ImplementationInstance)
            .OfType<PermissionRegistration>()
            .Select(registration => registration.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var permission in permissions)
        {
            ThrowIfNotAPermission(permission, nameof(permissions));
            if (!registered.Add(permission))
            {
                throw new InvalidOperationException($"The permission {permission} is already in the catalog: register each permission once, in its module.");
            }

            services.AddSingleton(new PermissionRegistration(permission, reach));
        }

        AddPermissionCatalog(services);
        return services;
    }

    /// <summary>
    /// The endpoints that require a permission outside <paramref name="catalog"/>, as <c>endpoint: permission</c>.
    /// A misspelled constant, or a module's permission it forgot to register, would otherwise be one that no role can hold, and that <c>GET /bff/user</c> never lists.
    /// </summary>
    internal static IEnumerable<string> FindUncataloguedPermissions(IEnumerable<Endpoint> endpoints, PermissionCatalog catalog) =>
        from endpoint in endpoints
        from policy in endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>()
        from requirement in policy.Requirements.OfType<PermissionRequirement>()
        where !catalog.Contains(requirement.Permission)
        select $"{endpoint.DisplayName}: {requirement.Permission}";

    // A singleton that collects the modules' registrations, whichever order they come in. An app without registrations gets an empty catalog.
    private static void AddPermissionCatalog(IServiceCollection services) =>
        services.TryAddSingleton(provider => new PermissionCatalog(provider.GetServices<PermissionRegistration>()));

    internal static void ThrowIfNotAPermission(string? permission, string parameterName)
    {
        if (permission is null || !PermissionName().IsMatch(permission))
        {
            throw new ArgumentException(
                $"'{permission}' is not a permission: use lowercase segments separated by dots, such as tenancy.branding.manage.", parameterName);
        }
    }

    // Two segments or more, as in documents.publish (ADR-0007) and tenancy.branding.manage.
    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z][a-z0-9_]*)+$")]
    private static partial Regex PermissionName();
}
