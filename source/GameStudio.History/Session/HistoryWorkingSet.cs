using System;
using System.Collections.Generic;
using System.IO;

namespace GameStudio.History
{
    // One exclusively admitted project. No leases, game images or delta buffers survive an operation.
    /// <summary>Reuses a verified metadata snapshot for one exclusively admitted project.</summary>
    public sealed class HistoryWorkingSet
    {
        internal HistorySnapshotDto? Snapshot { get; set; }

        /// <summary>Discards cached metadata so the next operation must read the journal again.</summary>
        public void Invalidate()
            => Snapshot = null;

        internal static void Check(HistoryMetadataDto expected, HistoryMetadataDto actual)
        {
            if (HistoryXml.MetadataFingerprint(expected) != HistoryXml.MetadataFingerprint(actual))
                throw new InvalidDataException(
                    "History changed since opening this project. Reopen it before continuing.");
        }

        internal static Dictionary<string, byte[]> CommitSources(IHistoryLease lease, HistorySnapshotDto snapshot)
        {
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            // Pin the current applied record and any Redo files this commit will retire.
            for (var index = Math.Max(0, snapshot.CursorIndex); index < snapshot.Chain.Count; index++)
            {
                var row = snapshot.Chain[index];
                var path = FolderHistory.Find(lease, row.Id);
                var bytes = SessionXml.Required(lease, path);
                using var stream = new MemoryStream(bytes, false);
                Check(row, HistoryXml.Read(stream).Metadata);
                if (snapshot.Records.ContainsKey(path) == false)
                    throw new InvalidDataException(
                        "History record moved outside its expected folder.");

                result.Add(path, bytes);
            }

            foreach (var pair in snapshot.Records)
            {
                if (pair.Value.State == "prepared")
                    result.Add(pair.Key, SessionXml.Required(lease, pair.Key));
            }

            return result;
        }
    }
}
