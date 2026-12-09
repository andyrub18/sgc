using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>The Identity module's events that reached a handler, each with the tenant the handler ran in (ADR-0005).</summary>
internal sealed class RecordedIdentityEvents
{
    public ConcurrentQueue<(IIntegrationEvent Event, TenantId? Tenant)> Handled { get; } = [];

    public Task RecordAsync(IIntegrationEvent integrationEvent, IServiceProvider services)
    {
        var tenant = services.GetRequiredService<ITenantContext>();
        Handled.Enqueue((integrationEvent, tenant.HasTenant ? tenant.TenantId : null));
        return Task.CompletedTask;
    }
}

/// <summary>Stands in for the audit module's handler (F2), for the hosts that record events (<see cref="BffHostOptions.RecordEvents"/>).</summary>
public static class UserSignedInRecordingHandler
{
    public static Task HandleAsync(UserSignedIn message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<RecordedIdentityEvents>().RecordAsync(message, services);
}

/// <summary>Stands in for the audit module's handler (F2), for the hosts that record events (<see cref="BffHostOptions.RecordEvents"/>).</summary>
public static class UserSignedOutRecordingHandler
{
    public static Task HandleAsync(UserSignedOut message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<RecordedIdentityEvents>().RecordAsync(message, services);
}
