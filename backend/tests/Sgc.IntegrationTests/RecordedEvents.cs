using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests;

/// <summary>
/// The integration events that reached a handler, each with the tenant the handler ran in (ADR-0005) and the origin it saw (ADR-0022),
/// on a test Host that records them
/// (<c>BffHostOptions.RecordEvents</c>, <c>ApiHostOptions.RecordEvents</c>). Each such Host registers it and every recording handler below.
/// </summary>
internal sealed class RecordedEvents
{
    public ConcurrentQueue<(IIntegrationEvent Event, TenantId? Tenant, HandledOrigin Origin)> Handled { get; } = [];

    public Task RecordAsync(IIntegrationEvent integrationEvent, IServiceProvider services)
    {
        var tenant = services.GetRequiredService<ITenantContext>();
        Handled.Enqueue((integrationEvent, tenant.HasTenant ? tenant.TenantId : null, HandledOrigin.Of(services)));
        return Task.CompletedTask;
    }
}

/// <summary>Stands in for the audit module's handler (F2).</summary>
public static class UserSignedInRecordingHandler
{
    public static Task HandleAsync(UserSignedIn message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<RecordedEvents>().RecordAsync(message, services);
}

/// <summary>Stands in for the audit module's handler (F2).</summary>
public static class UserSignedOutRecordingHandler
{
    public static Task HandleAsync(UserSignedOut message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<RecordedEvents>().RecordAsync(message, services);
}

/// <summary>Stands in for the audit module's handler (F2).</summary>
public static class TenantBrandingChangedRecordingHandler
{
    public static Task HandleAsync(TenantBrandingChanged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<RecordedEvents>().RecordAsync(message, services);
}
