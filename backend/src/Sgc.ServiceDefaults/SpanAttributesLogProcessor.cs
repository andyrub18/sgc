using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Sgc.ServiceDefaults;

/// <summary>
/// Copies <c>tenant.id</c> and <c>user.id</c> from the nearest span that has them (the current span, or one of its parents) onto each log record,
/// so that logs carry them as traces do (ADR-0005, C7). The request's span gets them from the tenant resolution middleware,
/// and a handler's span from the message tenant middleware. That covers the error log the exception handler writes after the request's
/// middleware has returned, which no log scope opened inside it would reach.
/// </summary>
internal sealed class SpanAttributesLogProcessor : BaseProcessor<LogRecord>
{
    /// <summary>The attributes copied: the names that Shared.Infrastructure's <c>TelemetryAttributes</c> gives them.</summary>
    internal static readonly string[] Copied = ["tenant.id", "user.id"];

    public override void OnEnd(LogRecord data)
    {
        if (Activity.Current is not { } current)
        {
            return;
        }

        List<KeyValuePair<string, object?>>? attributes = null;
        foreach (var name in Copied)
        {
            if (data.Attributes?.Any(attribute => attribute.Key == name) == true)
            {
                continue;
            }

            for (var span = current; span is not null; span = span.Parent)
            {
                if (span.GetTagItem(name) is { } value)
                {
                    (attributes ??= [.. data.Attributes ?? []]).Add(new(name, value));
                    break;
                }
            }
        }

        if (attributes is not null)
        {
            data.Attributes = attributes;
        }
    }
}
