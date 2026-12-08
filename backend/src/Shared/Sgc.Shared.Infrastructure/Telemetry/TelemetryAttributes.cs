namespace Sgc.Shared.Infrastructure.Telemetry;

/// <summary>
/// The attributes that tie telemetry to a tenant and a user (C7). <c>tenant.id</c> is also the name Wolverine gives the tenant of a message,
/// so a request and the messages it led to can be found together.
/// </summary>
public static class TelemetryAttributes
{
    public const string TenantId = "tenant.id";

    public const string UserId = "user.id";
}
