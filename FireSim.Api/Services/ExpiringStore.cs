using System.Collections.Concurrent;

namespace FireSim.Api.Services
{
    /// <summary>
    /// Thread-safe in-memory store whose entries expire after an idle period, with a size cap
    /// (least recently used entries are evicted first). Expired entries are swept on every add.
    /// </summary>
    public sealed class ExpiringStore<T> where T : class
    {
        private sealed class Entry(T value, DateTime now)
        {
            public T Value { get; } = value;
            public DateTime LastUsedUtc { get; set; } = now;
        }

        private readonly ConcurrentDictionary<string, Entry> _entries = new();
        private readonly TimeSpan _idleTimeout;
        private readonly int _maxEntries;
        private readonly TimeProvider _time;
        private readonly object _addLock = new();

        public ExpiringStore(TimeSpan idleTimeout, int maxEntries, TimeProvider? time = null)
        {
            if (idleTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(idleTimeout));
            if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
            _idleTimeout = idleTimeout;
            _maxEntries = maxEntries;
            _time = time ?? TimeProvider.System;
        }

        public int Count => _entries.Count;

        /// <summary>Stores a value under a new random id and returns the id.</summary>
        public string Add(T value)
        {
            string id = Guid.NewGuid().ToString("N");
            DateTime now = _time.GetUtcNow().UtcDateTime;

            lock (_addLock)
            {
                foreach (var (key, entry) in _entries)
                    if (now - entry.LastUsedUtc > _idleTimeout)
                        _entries.TryRemove(key, out _);

                while (_entries.Count >= _maxEntries)
                {
                    var oldest = _entries.MinBy(e => e.Value.LastUsedUtc);
                    _entries.TryRemove(oldest.Key, out _);
                }

                _entries[id] = new Entry(value, now);
            }
            return id;
        }

        /// <summary>Returns the value and marks it as used, or false if it is unknown or expired.</summary>
        public bool TryGet(string id, out T value)
        {
            DateTime now = _time.GetUtcNow().UtcDateTime;
            if (_entries.TryGetValue(id, out var entry))
            {
                if (now - entry.LastUsedUtc <= _idleTimeout)
                {
                    entry.LastUsedUtc = now;
                    value = entry.Value;
                    return true;
                }
                _entries.TryRemove(id, out _);
            }
            value = null!;
            return false;
        }

        public bool Remove(string id) => _entries.TryRemove(id, out _);
    }
}
