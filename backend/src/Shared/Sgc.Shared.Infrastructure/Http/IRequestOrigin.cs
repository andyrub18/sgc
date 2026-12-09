using System.Net;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// Where the current request, or the request that led to the current message, came from (ADR-0022): the audit log records it with each entry.
/// A message's handler sees the origin of the request that saved its event, even several events down a chain.
/// Work that no request started, such as a job, has no IP address or user agent.
/// </summary>
/// <remarks>
/// The IP address and the user agent are personal data. Never put them in a log, a span, an error response or an integration event.
/// Modules read them here, never from envelope headers (ADR-0019).
/// </remarks>
public interface IRequestOrigin
{
    /// <summary>
    /// The client's IP address, as the connection gives it: behind a reverse proxy, the proxy's address until forwarded headers are configured.
    /// An IPv4 address that reached an IPv6 socket is given as IPv4, and an IPv6 address has no zone.
    /// </summary>
    IPAddress? IpAddress { get; }

    /// <summary>The request's <c>User-Agent</c> header, cut to <see cref="RequestOrigin.UserAgentMaxLength"/> characters.</summary>
    string? UserAgent { get; }

    /// <summary>
    /// The request's W3C trace id (32 lowercase hexadecimal digits), which ties an audit entry to the request's trace and logs.
    /// A message's handler gets it from its envelope's correlation id. For an event saved outside a request, that's the trace id
    /// of the code that saved it, or, when no span is recorded, an id Wolverine makes up. Null outside a request and a message.
    /// </summary>
    string? CorrelationId { get; }
}
