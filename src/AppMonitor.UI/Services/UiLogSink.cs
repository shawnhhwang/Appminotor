using Serilog.Core;
using Serilog.Events;

namespace AppMonitor.UI.Services;

public sealed record UiLogEntry(
    DateTimeOffset Timestamp,
    LogEventLevel Level,
    string FormattedLine);

public sealed class UiLogSink : ILogEventSink
{
    private readonly object _lock = new();
    private readonly Queue<UiLogEntry> _buffer = new();
    private int _maxEntries;

    public event Action<UiLogEntry>? EntryAdded;

    public UiLogSink(int maxEntries = 500)
    {
        _maxEntries = Math.Max(50, maxEntries);
    }

    public void SetMaxEntries(int maxEntries)
    {
        lock (_lock)
        {
            _maxEntries = Math.Max(50, maxEntries);
            while (_buffer.Count > _maxEntries)
                _buffer.Dequeue();
        }
    }

    public void Emit(LogEvent logEvent)
    {
        var levelTag = logEvent.Level switch
        {
            LogEventLevel.Verbose => "VRB",
            LogEventLevel.Debug => "DBG",
            LogEventLevel.Information => "INF",
            LogEventLevel.Warning => "WRN",
            LogEventLevel.Error => "ERR",
            LogEventLevel.Fatal => "FTL",
            _ => "LOG"
        };

        var message = logEvent.RenderMessage();
        if (logEvent.Exception is not null)
        {
            message = $"{message} | {logEvent.Exception.Message}";
        }

        var line = $"{logEvent.Timestamp.LocalDateTime:HH:mm:ss} [{levelTag}] {message}";
        var entry = new UiLogEntry(logEvent.Timestamp, logEvent.Level, line);

        lock (_lock)
        {
            _buffer.Enqueue(entry);
            while (_buffer.Count > _maxEntries)
                _buffer.Dequeue();
        }

        EntryAdded?.Invoke(entry);
    }

    public IReadOnlyList<UiLogEntry> GetSnapshot()
    {
        lock (_lock)
            return [.. _buffer];
    }

    public void Clear()
    {
        lock (_lock)
            _buffer.Clear();
    }
}
