using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace FileGuard.IntegrationTests.Support;

/// <summary>
/// A test helper that collects everything FileGuard logs, so end-to-end tests can check what the user would have seen on the console,
/// for example "Modified: C:\...\a.txt". Each message is stored as "Level: text".
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyCollection<string> Messages => _messages.ToArray();

    public bool Contains(string text) => _messages.Any(m => m.Contains(text, StringComparison.OrdinalIgnoreCase));

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(_messages);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            messages.Enqueue($"{logLevel}: {formatter(state, exception)}");
    }
}
