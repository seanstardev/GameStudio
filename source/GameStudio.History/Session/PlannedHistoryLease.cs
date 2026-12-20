using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GameStudio.History
{
    /// <summary>Adapts a history lease to the records needed by a planned change.</summary>
    internal sealed class PlannedHistoryLease : IHistoryLease
    {
        private readonly IHistoryLease _source;
        private readonly IReadOnlyDictionary<string, byte[]> _records;

        internal PlannedHistoryLease(IHistoryLease source, IReadOnlyDictionary<string, byte[]> records)
        {
            _source = source
                ?? throw new ArgumentNullException(nameof(source));

            _records = records
                ?? throw new ArgumentNullException(nameof(records));
        }

        public string GameId
            => _source.GameId;

        public Stream? OpenRead(string path)
        {
            if (_records.TryGetValue(path, out var bytes))
                return new MemoryStream(bytes, false);
            if (path == "state/base.html" || path == "game.html")
                return _source.OpenRead(path);

            return null;
        }

        public IReadOnlyList<string> ListChanges()
            => _records.Keys.ToArray();

        public void Replace(string path, byte[] bytes, string? expectedSha256)
            => throw new InvalidOperationException(
                "A planned history view cannot write.");

        public void Delete(string path, string expectedSha256)
            => throw new InvalidOperationException(
                "A planned history view cannot delete.");

        public void Dispose() { }
    }
}
