using System;

namespace GameStudio.Engine
{
    internal sealed class ValidationCacheSnapshotDto
    {
        public string Name { get; }
        public int Entries { get; }
        public long EstimatedBytes { get; }
        public long Hits { get; }
        public long Misses { get; }
        public long Evictions { get; }
        public long Oversized { get; }

        internal ValidationCacheSnapshotDto(string name, int entries, long bytes, long hits, long misses, long evictions, long oversized)
        {
            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            Entries = entries;
            EstimatedBytes = bytes;
            Hits = hits;
            Misses = misses;
            Evictions = evictions;
            Oversized = oversized;
        }
    }
}
