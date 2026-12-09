using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.IntegrationTests;

/// <summary>The origin a handler saw (<see cref="IRequestOrigin"/>, ADR-0022), as text, or the one a test gives the scope it saves in.</summary>
internal sealed record HandledOrigin(string? IpAddress, string? UserAgent, string? CorrelationId)
{
    /// <summary>The origin of the scope <paramref name="services"/> belong to.</summary>
    public static HandledOrigin Of(IServiceProvider services)
    {
        var origin = services.GetRequiredService<IRequestOrigin>();
        return new HandledOrigin(origin.IpAddress?.ToString(), origin.UserAgent, origin.CorrelationId);
    }
}
