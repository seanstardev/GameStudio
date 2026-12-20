using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GameStudio.History
{
    // Operation-owned proof. It is never read from disk or reused after the owning lease ends.
    internal sealed class FolderPublicationProofDto
    {
        private readonly byte[] _manifest;
        private readonly Dictionary<string, (byte[] Bytes, string Hash)> _payloads;
        internal HistorySnapshotDto Snapshot { get; }
        internal HistoryChangeDto? Change { get; }

        internal FolderPublicationProofDto(byte[] manifest, Dictionary<string, byte[]> payloads,
            Dictionary<string, string> hashes, HistorySnapshotDto snapshot, HistoryChangeDto? change)
        {
            if (manifest == null)
                throw new ArgumentNullException(nameof(manifest));
            if (payloads == null)
                throw new ArgumentNullException(nameof(payloads));

            if (hashes == null)
                throw new ArgumentNullException(nameof(hashes));

            // Only private operation buffers enter this map. The storage adapter gets separate write buffers.
            _manifest = manifest.ToArray();
            _payloads = payloads.ToDictionary(pair => pair.Key, pair => (pair.Value, hashes[pair.Key]), StringComparer.Ordinal);

            Snapshot = snapshot
                ?? throw new ArgumentNullException(nameof(snapshot));

            Change = change;
        }

        internal byte[] ReadUnchanged(IHistoryLease lease, string path, byte[] buffer)
        {
            if (!_payloads.TryGetValue(path, out var expected) || !SessionXml.Matches(lease, path, expected.Bytes, buffer))
                throw new InvalidDataException(
                    "History record changed after save preparation.");

            return expected.Bytes;
        }

        // Only ReadUnchanged hands back the exact pinned array after a fresh byte comparison.
        internal string? VerifiedHash(string path, byte[] bytes)
            => _payloads.TryGetValue(path, out var expected) && ReferenceEquals(bytes, expected.Bytes)
                ? expected.Hash
                : null;

        internal void Verify(byte[] manifest, Dictionary<string, byte[]> payloads)
        {
            if (manifest.SequenceEqual(_manifest) == false || payloads.Count != _payloads.Count
                || payloads.Any(pair => _payloads.TryGetValue(pair.Key, out var expected) == false
                    || (ReferenceEquals(pair.Value, expected.Bytes) == false && pair.Value.SequenceEqual(expected.Bytes) == false)))
                throw new InvalidDataException(
                    "Pending history differs from its operation-owned verified plan.");
        }
    }
}
