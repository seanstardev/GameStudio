using System;
using System.Collections.Generic;

namespace GameStudio.Engine
{
    // Holds completed immutable results only. Validation and caller callbacks never run inside its lock.
    /// <summary>Holds bounded validation results so unchanged inputs can reuse prior checks.</summary>
    internal sealed class ValidationCache<T> where T : class
    {
        private readonly string _name;
        private readonly int _maximumEntries;
        private readonly long _maximumBytes;
        private readonly object _gate = new();
        private readonly Dictionary<string, LinkedListNode<EntryDto>> _entries = new(StringComparer.Ordinal);
        private readonly LinkedList<EntryDto> _recent = new();
        private long _bytes;
        private long _hits;
        private long _misses;
        private long _evictions;
        private long _oversized;

        internal ValidationCache(string name, int maximumEntries, long maximumBytes)
        {
            _name = name
                ?? throw new ArgumentNullException(nameof(name));

            if (maximumEntries <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumEntries));
            if (maximumBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumBytes));

            _maximumEntries = maximumEntries;
            _maximumBytes = maximumBytes;
        }

        internal T? Find(string key)
        {
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var node) == false)
                {
                    _misses++;
                    return null;
                }

                _recent.Remove(node);
                _recent.AddFirst(node);
                _hits++;

                return node.Value.Value;
            }
        }

        internal void Store(string key, T value, long estimatedBytes)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            if (estimatedBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(estimatedBytes));

            lock (_gate)
            {
                var overhead = 192L + key.Length * 2L;

                if (estimatedBytes > _maximumBytes - overhead)
                {
                    _oversized++;
                    return;
                }

                estimatedBytes += overhead;

                if (_entries.TryGetValue(key, out var previous))
                    Remove(previous);

                while (_entries.Count >= _maximumEntries || _bytes > _maximumBytes - estimatedBytes)
                {
                    Remove(_recent.Last!);
                    _evictions++;
                }

                var node = _recent.AddFirst(new EntryDto(key, value, estimatedBytes));
                _entries.Add(key, node);
                _bytes += estimatedBytes;
            }
        }

        internal ValidationCacheSnapshotDto Snapshot()
        {
            lock (_gate)
                return new ValidationCacheSnapshotDto(_name, _entries.Count, _bytes, _hits, _misses, _evictions, _oversized);
        }

        internal void Clear()
        {
            lock (_gate)
            {
                _entries.Clear();
                _recent.Clear();
                _bytes = _hits = _misses = _evictions = _oversized = 0;
            }
        }

        private void Remove(LinkedListNode<EntryDto> node)
        {
            _entries.Remove(node.Value.Key);
            _recent.Remove(node);
            _bytes -= node.Value.Bytes;
        }

        private sealed class EntryDto
        {
            internal string Key { get; }
            internal T Value { get; }
            internal long Bytes { get; }

            internal EntryDto(string key, T value, long bytes)
            {
                Key = key
                    ?? throw new ArgumentNullException(nameof(key));

                Value = value
                    ?? throw new ArgumentNullException(nameof(value));

                Bytes = bytes;
            }
        }
    }
}
