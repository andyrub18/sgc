using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Sgc.IntegrationTests;

/// <summary>
/// Records a Host's log entries and the scopes they're written in, for a test that checks what's logged: add it to the Host's services
/// as an <see cref="ILoggerProvider"/>. The Host exports scopes with its logs (<c>IncludeScopes</c>), such as the HTTP client's request URL.
/// </summary>
internal sealed class LogRecorder : ILoggerProvider
{
    public ConcurrentQueue<(string Category, LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    /// <summary>Each scope begun, as its text.</summary>
    public ConcurrentQueue<(string Category, string Scope)> Scopes { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(LogRecorder recorder, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            recorder.Scopes.Enqueue((category, state.ToString() ?? string.Empty));
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            recorder.Entries.Enqueue((category, logLevel, formatter(state, exception), exception));
    }
}
