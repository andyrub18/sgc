using System.Diagnostics;

namespace Sgc.Shared.Infrastructure.Telemetry;

/// <summary>The source of SGC's own spans (C7): a migration run now, jobs later. ServiceDefaults records it.</summary>
public static class SgcTelemetry
{
    public const string SourceName = "Sgc";

    /// <summary>
    /// Start a span from it around work that runs outside a request or a message, so that its database queries are recorded:
    /// Npgsql's spans without a parent aren't (ServiceDefaults).
    /// </summary>
    public static readonly ActivitySource Source = new(SourceName);
}
