using System.Diagnostics;
using OpenTelemetry;

namespace Sgc.ServiceDefaults;

/// <summary>
/// Records Npgsql's spans only when they belong to something: a request, a message, or another span of the application.
/// Wolverine polls its tables every second, outside any of those, and each poll would otherwise be a trace of its own,
/// drowning the requests in the Aspire dashboard (C7).
/// </summary>
/// <remarks>
/// A span that isn't recorded is still created, so the commands inside requests keep their parent; the exporter just skips it.
/// </remarks>
internal sealed class BackgroundQueryFilter : BaseProcessor<Activity>
{
    public const string NpgsqlSource = "Npgsql";

    public override void OnStart(Activity data)
    {
        if (data.Source.Name == NpgsqlSource && data.Parent is null && data.ParentSpanId == default)
        {
            data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
            data.IsAllDataRequested = false;
        }
    }
}
