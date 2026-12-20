using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Heroes.Core.Tests;

/// <summary>Captures every log line and exception, for the S2 check that the token appears nowhere.</summary>
public sealed class ListLogger : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public ILogger<T> For<T>() => new LoggerFactory([this]).CreateLogger<T>();
    public string All => string.Join("\n", Lines);
    public void Dispose() { }

    sealed class Logger(ListLogger owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {state} {exception}");
    }
}
