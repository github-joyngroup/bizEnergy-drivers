using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Sdk.Base;

public sealed record DriverLogEntry(
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp,
    [property: JsonPropertyName("level")] string Level,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("message")] string Message);

public sealed class DriverLogRing
{
    public static readonly DriverLogRing Instance = new();

    private readonly ConcurrentQueue<DriverLogEntry> _entries = new();
    private const int MaxEntries = 2000;

    public void Add(LogLevel level, string category, string message)
    {
        _entries.Enqueue(new DriverLogEntry(DateTimeOffset.UtcNow, level.ToString(), category, message));
        while (_entries.Count > MaxEntries)
            _entries.TryDequeue(out _);
    }

    public IReadOnlyList<DriverLogEntry> GetRecent(int count = 200)
    {
        return _entries.ToArray().TakeLast(count).ToList();
    }
}

public sealed class DriverLogRingProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new RingLogger(categoryName);
    public void Dispose() { }

    private sealed class RingLogger : ILogger
    {
        private readonly string _category;

        public RingLogger(string category) => _category = category;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var msg = formatter(state, exception);
            if (exception is not null)
                msg += $"\n{exception}";
            DriverLogRing.Instance.Add(logLevel, _category, msg);
        }
    }
}
