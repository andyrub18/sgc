using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Sgc.Shared.Infrastructure.Security;

/// <summary>
/// Endpoint permissions (ADR-0007, task D4): <see cref="RequirePermission{TBuilder}"/> on every endpoint, checked by the authorization middleware
/// against the registered <see cref="IPermissionResolver"/>.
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
    /// A handler checks a resource's scope through <c>IAuthorizationService</c> (ADR-0007).
    /// </remarks>
    /// <param name="builder">An endpoint, or a group: every endpoint in it then requires the permission.</param>
    /// <param name="permission">A permission constant from a module's Contracts, <c>&lt;module&gt;.&lt;resource&gt;.&lt;action&gt;</c> in lowercase,
    /// such as <c>tenancy.branding.manage</c>.</param>
    /// <exception cref="ArgumentException">The permission isn't lowercase segments separated by dots.</exception>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (permission is null || !PermissionName().IsMatch(permission))
        {
            throw new ArgumentException(
                $"'{permission}' is not a permission: use lowercase segments separated by dots, such as tenancy.branding.manage.", nameof(permission));
        }

        var policy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission))
            .Build();

        return builder.RequireAuthorization(policy);
    }

    /// <summary>
    /// Registers authorization with the permission check: <typeparamref name="TResolver"/> as the scoped <see cref="IPermissionResolver"/>,
    /// and the 403 with its own code for a missing permission. Register it once, in the module that owns permissions.
    /// </summary>
    /// <exception cref="InvalidOperationException">A resolver is already registered. Otherwise the last one would win without a word,
    /// and the Phase 0 resolver could stay in force beside the Access module's (Phase 1).</exception>
    public static IServiceCollection AddPermissionAuthorization<TResolver>(this IServiceCollection services)
        where TResolver : class, IPermissionResolver
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.FirstOrDefault(service => service.ServiceType == typeof(IPermissionResolver)) is { } registered)
        {
            throw new InvalidOperationException(
                $"An IPermissionResolver is already registered ({registered.ImplementationType?.Name ?? "a factory or an instance"}): register only one.");
        }

        services.AddAuthorization();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionAuthorizationHandler>());
        services.Replace(ServiceDescriptor.Singleton<IAuthorizationMiddlewareResultHandler, PermissionDeniedResultHandler>());
        services.AddScoped<IPermissionResolver, TResolver>();
        return services;
    }

    // Two segments or more, as in documents.publish (ADR-0007) and tenancy.branding.manage.
    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z][a-z0-9_]*)+$")]
    private static partial Regex PermissionName();
}
