using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Sgc.Shared.Infrastructure.Http;

namespace Sgc.Shared.Tests.Http;

public sealed class RequestOriginTests
{
    [Fact]
    public void Capture_RecordsTheClientAddress_TheUserAgent_AndTheTraceIdOfTheRequestsSpan()
    {
        using var span = new Activity("request").SetIdFormat(ActivityIdFormat.W3C).Start();
        var context = Request("203.0.113.7", "Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0", span);
        var origin = new RequestOrigin();

        origin.Capture(context);

        Assert.Equal(IPAddress.Parse("203.0.113.7"), origin.IpAddress);
        Assert.Equal("Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0", origin.UserAgent);
        Assert.Equal(span.TraceId.ToHexString(), origin.CorrelationId);
        Assert.Matches("^[0-9a-f]{32}$", origin.CorrelationId);
    }

    [Fact]
    public void Capture_OfARequestWithoutAddressUserAgentOrSpan_HasNoOrigin()
    {
        var origin = new RequestOrigin();

        origin.Capture(new DefaultHttpContext());

        Assert.Equal((null, null, null), (origin.IpAddress, origin.UserAgent, origin.CorrelationId));
    }

    [Fact]
    public void Capture_OfASpanThatIsntW3C_HasNoCorrelationId()
    {
        using var span = new Activity("request").SetIdFormat(ActivityIdFormat.Hierarchical).Start();
        var origin = new RequestOrigin();

        origin.Capture(Request("203.0.113.7", "curl/8.11.1", span));

        Assert.Null(origin.CorrelationId);
    }

    [Theory]
    [InlineData("::ffff:192.0.2.1", "192.0.2.1")] // an IPv4 client of a dual-stack socket
    [InlineData("fe80::1%3", "fe80::1")] // the zone names an interface of the server
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("192.0.2.1", "192.0.2.1")]
    public void Set_GivesTheSameClientTheSameAddress(string address, string expected)
    {
        var origin = new RequestOrigin();

        origin.Set(IPAddress.Parse(address), null, null);

        Assert.Equal(expected, origin.IpAddress?.ToString());
    }

    [Fact]
    public void Set_CutsALongUserAgent()
    {
        var origin = new RequestOrigin();

        origin.Set(null, new string('a', RequestOrigin.UserAgentMaxLength + 1), null);

        Assert.Equal(new string('a', RequestOrigin.UserAgentMaxLength), origin.UserAgent);
    }

    [Fact]
    public void Set_NeverKeepsHalfOfASurrogatePair()
    {
        var origin = new RequestOrigin();

        origin.Set(null, new string('a', RequestOrigin.UserAgentMaxLength - 1) + "😀", null);

        Assert.Equal(new string('a', RequestOrigin.UserAgentMaxLength - 1), origin.UserAgent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Set_TurnsEmptyValuesIntoNull(string empty)
    {
        var origin = new RequestOrigin();

        origin.Set(null, empty, empty);

        Assert.Equal((null, null), (origin.UserAgent, origin.CorrelationId));
    }

    private static DefaultHttpContext Request(string address, string userAgent, Activity span)
    {
        var context = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(address) }, Request = { Headers = { UserAgent = userAgent } } };
        context.Features.Set<IHttpActivityFeature>(new ActivityFeature(span));
        return context;
    }

    private sealed class ActivityFeature(Activity activity) : IHttpActivityFeature
    {
        public Activity Activity { get; set; } = activity;
    }
}
