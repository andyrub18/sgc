using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Sgc.Shared.Infrastructure.Http;

/// <summary>
/// The scoped <see cref="IRequestOrigin"/>, its only implementation (an architecture test checks it). Only this assembly sets it:
/// the tenant resolution middleware for a request, and the message middleware for a message, from its envelope (ADR-0022).
/// </summary>
public sealed class RequestOrigin : IRequestOrigin
{
    /// <summary>The longest user agent kept. A longer header is cut, so that a client can't fill the audit log with it.</summary>
    public const int UserAgentMaxLength = 512;

    /// <inheritdoc />
    public IPAddress? IpAddress { get; private set; }

    /// <inheritdoc />
    public string? UserAgent { get; private set; }

    /// <inheritdoc />
    public string? CorrelationId { get; private set; }

    /// <summary>Records the origin of the request <paramref name="context"/>, with the trace id of its span.</summary>
    internal void Capture(HttpContext context)
    {
        // The request's own span, even if a middleware before this one started a child span.
        var span = context.Features.Get<IHttpActivityFeature>()?.Activity;
        Set(
            context.Connection.RemoteIpAddress,
            context.Request.Headers.UserAgent.ToString(),
            span is { IdFormat: ActivityIdFormat.W3C } ? span.TraceId.ToHexString() : null);
    }

    /// <summary>Sets the origin of this scope, normalized as <see cref="IRequestOrigin"/> describes it. Empty values become null.</summary>
    internal void Set(IPAddress? ipAddress, string? userAgent, string? correlationId)
    {
        IpAddress = Normalize(ipAddress);
        UserAgent = Cut(userAgent, UserAgentMaxLength);
        CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId;
    }

    // The same client always gets the same address: a dual-stack socket gives an IPv4 client as ::ffff:a.b.c.d, and a zone (fe80::1%eth0)
    // names an interface of this server, not something about the client.
    private static IPAddress? Normalize(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        // ScopeId throws on an IPv4 address, so the family is checked first.
        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId != 0 ? new IPAddress(address.GetAddressBytes()) : address;
    }

    private static string? Cut(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        // Never keep half of a surrogate pair.
        return value[..(char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength)];
    }
}
