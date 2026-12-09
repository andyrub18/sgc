using System.Net;
using Microsoft.Extensions.Logging;
using Sgc.Shared.Infrastructure.Http;
using Wolverine;

namespace Sgc.Shared.Infrastructure.Messaging;

/// <summary>
/// Restores the origin of the request that led to a message, before its handler runs (ADR-0022): the outbox writes the request's IP address
/// and user agent as headers of the envelope, and its trace id as the envelope's correlation id. This sets them on the message's
/// <see cref="RequestOrigin"/>, which the handler reads as <see cref="IRequestOrigin"/>, and which an event the handler raises carries on.
/// Wolverine stores the headers with the envelope, so a retry or a replayed dead letter gets the same origin.
/// </summary>
/// <remarks>Public only because Wolverine's generated code calls it (ADR-0019). Never call it yourself.</remarks>
public static partial class MessageOriginMiddleware
{
    /// <summary>The envelope header that holds the request's IP address.</summary>
    internal const string IpAddressHeader = "sgc-ip";

    /// <summary>The envelope header that holds the request's user agent.</summary>
    internal const string UserAgentHeader = "sgc-user-agent";

    /// <summary>Called by Wolverine before each handler of an SGC message.</summary>
    public static void Before(Envelope envelope, RequestOrigin origin, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        IPAddress? ipAddress = null;
        if (envelope.TryGetHeader(IpAddressHeader, out var ip) && !IPAddress.TryParse(ip, out ipAddress))
        {
            // Something other than the outbox wrote it. The message still runs, without an address: an audit fact isn't lost over it.
            // The value isn't logged: it could be personal data.
            LogInvalidIpAddress(loggerFactory.CreateLogger(typeof(MessageOriginMiddleware)), envelope.Id);
        }

        envelope.TryGetHeader(UserAgentHeader, out var userAgent);
        origin.Set(ipAddress, userAgent, envelope.CorrelationId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Message {MessageId} carries an IP address header that isn't an IP address; it runs without one")]
    private static partial void LogInvalidIpAddress(ILogger logger, Guid messageId);
}
