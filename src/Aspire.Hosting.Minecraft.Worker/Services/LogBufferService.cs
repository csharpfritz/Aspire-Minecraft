using System.Collections.Concurrent;

namespace Aspire.Hosting.Minecraft.Worker.Services;

/// <summary>
/// A single structured log entry received from a monitored Aspire resource.
/// </summary>
internal sealed record LogEntry(DateTime Timestamp, string ResourceName, string Severity, string Message);

/// <summary>
/// Per-resource circular buffer of recent log entries received via the /log-notification webhook.
/// Used by TextDisplayConsoleService to render live log feeds on building 3rd-floor consoles.
/// </summary>
internal sealed class LogBufferService
{
    private const int Capacity = 20;

    private readonly ConcurrentDictionary<string, CircularBuffer> _buffers =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a log entry for the specified resource.</summary>
    public void Add(LogEntry entry)
    {
        _buffers.GetOrAdd(entry.ResourceName, _ => new CircularBuffer(Capacity)).Add(entry);
    }

    /// <summary>Returns the most recent <paramref name="count"/> entries for a resource, newest last.</summary>
    public IReadOnlyList<LogEntry> GetRecent(string resourceName, int count = 8)
    {
        if (!_buffers.TryGetValue(resourceName, out var buffer))
            return Array.Empty<LogEntry>();

        var all = buffer.ToList();
        return all.Count <= count ? all : all.Skip(all.Count - count).ToList();
    }

    /// <summary>Returns all resource names that have log entries.</summary>
    public IReadOnlyCollection<string> GetAllResourceNames() => _buffers.Keys.ToArray();

    private sealed class CircularBuffer(int capacity)
    {
        private readonly LogEntry?[] _items = new LogEntry[capacity];
        private int _head;
        private int _count;

        public void Add(LogEntry entry)
        {
            lock (_items)
            {
                _items[_head] = entry;
                _head = (_head + 1) % capacity;
                if (_count < capacity) _count++;
            }
        }

        public IReadOnlyList<LogEntry> ToList()
        {
            lock (_items)
            {
                var result = new LogEntry[_count];
                if (_count < capacity)
                {
                    for (int i = 0; i < _count; i++)
                        result[i] = _items[i]!;
                }
                else
                {
                    // Buffer full: oldest item is at _head, wrap around
                    var tailLength = capacity - _head;
                    Array.Copy(_items, _head, result, 0, tailLength);
                    Array.Copy(_items, 0, result, tailLength, _head);
                }
                return result;
            }
        }
    }
}
