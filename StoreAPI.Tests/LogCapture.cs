using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace StoreAPI.Tests;

/// <summary>
/// Keeps every log line written through it, so a test can check what was
/// logged (and what never was). Use it as a logger, or register it as an
/// <see cref="ILoggerProvider"/> to catch a hosted app's logs.
/// </summary>
public sealed class LogCapture : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Category, string Message)> Entries { get; } = new();

    /// <summary>Everything logged, one line per entry, exceptions included.</summary>
    public string Text => string.Join("\n", Entries.Select(e => $"{e.Level} {e.Category}: {e.Message}"));

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    private sealed class Logger(LogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (exception is not null) message += " | " + exception;
            owner.Entries.Enqueue((logLevel, category, message));
        }
    }
}
