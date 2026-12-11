using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Wolverine;

namespace Sgc.Shared.Tests.Messaging;

public sealed class MessageOriginMiddlewareTests
{
    private const string Trace = "4bf92f3577b34da6a3ce929d0e0e4736";

    [Fact]
    public void Before_RestoresTheOriginOfTheRequest_FromTheEnvelope()
    {
        var envelope = new Envelope { CorrelationId = Trace };
        envelope.Headers[MessageOriginMiddleware.IpAddressHeader] = "203.0.113.7";
        envelope.Headers[MessageOriginMiddleware.UserAgentHeader] = "curl/8.11.1";
        var origin = new RequestOrigin();

        MessageOriginMiddleware.Before(envelope, origin, NullLoggerFactory.Instance);

        Assert.Equal((IPAddress.Parse("203.0.113.7"), "curl/8.11.1", Trace), (origin.IpAddress, origin.UserAgent, origin.CorrelationId));
    }

    [Fact]
    public void Before_WithoutOriginHeaders_KeepsOnlyTheCorrelationId()
    {
        var origin = new RequestOrigin();

        MessageOriginMiddleware.Before(new Envelope { CorrelationId = Trace }, origin, NullLoggerFactory.Instance);

        Assert.Equal((null, null, Trace), (origin.IpAddress, origin.UserAgent, origin.CorrelationId));
    }

    [Fact]
    public void Before_WithAnAddressThatIsntOne_RunsWithoutAnAddress_AndLogsOnlyTheMessageId()
    {
        var envelope = new Envelope { CorrelationId = Trace };
        envelope.Headers[MessageOriginMiddleware.IpAddressHeader] = "client-of-acme";
        envelope.Headers[MessageOriginMiddleware.UserAgentHeader] = "curl/8.11.1";
        var origin = new RequestOrigin();
        var logs = new RecordingLoggerFactory();

        MessageOriginMiddleware.Before(envelope, origin, logs);

        Assert.Equal((null, "curl/8.11.1", Trace), (origin.IpAddress, origin.UserAgent, origin.CorrelationId));
        var (level, message) = Assert.Single(logs.Records);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains(envelope.Id.ToString(), message, StringComparison.Ordinal);
        Assert.DoesNotContain("client-of-acme", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Before_NormalizesWhatItRestores_AsACapturedOriginIs()
    {
        var envelope = new Envelope();
        envelope.Headers[MessageOriginMiddleware.IpAddressHeader] = "::ffff:192.0.2.1";
        envelope.Headers[MessageOriginMiddleware.UserAgentHeader] = new string('a', RequestOrigin.UserAgentMaxLength + 10);
        var origin = new RequestOrigin();

        MessageOriginMiddleware.Before(envelope, origin, NullLoggerFactory.Instance);

        Assert.Equal(IPAddress.Parse("192.0.2.1"), origin.IpAddress);
        Assert.Equal(RequestOrigin.UserAgentMaxLength, origin.UserAgent?.Length);
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory, ILogger
    {
        public List<(LogLevel Level, string Message)> Records { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Records.Add((logLevel, formatter(state, exception)));

        public void Dispose()
        {
        }
    }
}
