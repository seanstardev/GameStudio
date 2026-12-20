using System;
using System.Collections.Generic;
using System.Linq;

namespace GameStudio.App
{
    internal sealed class CardArrivalTracker
    {
        private readonly HashSet<string> _pending;
        private HashSet<string>? _known;

        public bool HasBaseline
            => _known != null;

        public CardArrivalTracker(StringComparer comparer)
        {
            ArgumentNullException.ThrowIfNull(comparer);
            _pending = new HashSet<string>(comparer);
        }

        public void Reset()
        {
            _known = null;
            _pending.Clear();
        }

        // Only authoritative snapshots count. An empty first collection is a valid baseline.
        public void Observe(IEnumerable<string> ids)
        {
            ArgumentNullException.ThrowIfNull(ids);
            var current = ids.ToHashSet(_pending.Comparer);
            if (_known != null)
            {
                _pending.IntersectWith(current);
                foreach (var id in current)
                    if (_known.Contains(id) == false)
                        _pending.Add(id);
            }
            _known = current;
        }

        public bool Take(string id)
            => _pending.Remove(id);
    }
}
